using PacCollector.Application.Dtos;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.UseCases;

public sealed class ListInstrumentsUseCase
{
    private readonly IInstrumentRepository _instruments;
    private readonly TimeProvider _time;
    private readonly IConfigStore _config;
    private readonly IListenerControl? _listeners;
    private readonly IHostInfo? _host;
    private readonly ISampleRepository? _samples;

    public ListInstrumentsUseCase(
        IInstrumentRepository instruments, TimeProvider time, IConfigStore config,
        IListenerControl? listeners = null, IHostInfo? host = null, ISampleRepository? samples = null)
    {
        _listeners = listeners;
        _host = host;
        _samples = samples;
        _instruments = instruments;
        _time = time;
        _config = config;
    }

    public async Task<IReadOnlyList<InstrumentOutputDto>> ExecuteAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        var entities = await _instruments.ListAllAsync(ct);
        var threshold = TimeSpan.FromSeconds(_config.Snapshot().General.OnlineThresholdSeconds);
        // lo que se sabe ahora de los equipos en consulta: de ahi sale su "en linea"
        var polls = (_listeners?.PollDevices ?? Array.Empty<PollDeviceStatus>())
            .GroupBy(p => p.Serial, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        // cuantas muestras de cada equipo esperan todavia su carpeta destino
        var waiting = _samples is null
            ? new Dictionary<string, int>()
            : await _samples.CountAwaitingFolderAsync(ct);
        return entities.Select(i => InstrumentOutputDto.FromEntity(
            i, now, threshold,
            polls.GetValueOrDefault(i.Serial.AsString),
            AddressUnavailable(i)) with
        {
            WaitingForFolder = waiting.GetValueOrDefault(i.Serial.AsString),
        }).ToList();
    }

    // true si no hay una direccion del equipo para mostrar porque llega por la direccion
    // interna compartida de Docker Desktop. Dos casos: la que quedo guardada es esa
    // direccion (equipos dados de alta antes de este arreglo); o el equipo ya mando
    // algo y no quedo ninguna, que es lo que pasa ahora cuando llega por ahi.
    private bool AddressUnavailable(Instrument i)
    {
        if (_host is null) return false;
        if (_host.IsSharedSourceAddress(i.LastIp)) return true;
        return string.IsNullOrWhiteSpace(i.LastIp)
               && i.Connection != InstrumentConnection.Poll
               && i.LastSeenAt > DateTimeOffset.UnixEpoch
               && _host.InContainer();
    }
}

// datos de catalogo de un equipo. En cada campo: null = no tocar lo que habia.
public sealed record SaveInstrumentInput(
    string Serial,
    string? AnalyzerType = null,
    string? Alias = null,
    bool? Enabled = null,
    string? Connection = null,
    string? Notes = null,
    string? Ip = null,
    int? PollPort = null,
    int? PollIntervalMs = null,
    bool? PollReadResults = null,
    bool? PollAckResults = null);

public sealed record SaveInstrumentResult(bool Ok, IReadOnlyList<string> Errors, bool Created, InstrumentOutputDto? Instrument);

// da de alta un equipo a mano, o cambia sus datos de catalogo. Es la unica
// operacion que modifica el tipo, el habilitado, la conexion y las notas.
public sealed class SaveInstrumentUseCase
{
    private readonly IConfigStore _config;
    private readonly IInstrumentRepository _instruments;
    private readonly TimeProvider _time;
    private readonly IListenerControl _listeners;

    public SaveInstrumentUseCase(IInstrumentRepository instruments, TimeProvider time, IListenerControl listeners, IConfigStore config)
    {
        _config = config;
        _instruments = instruments;
        _time = time;
        _listeners = listeners;
    }

    public async Task<SaveInstrumentResult> ExecuteAsync(SaveInstrumentInput input, CancellationToken ct = default)
    {
        AnalyzerSerial serial;
        try { serial = AnalyzerSerial.Create(input.Serial); }
        catch (Exception e) when (e is PacCollector.Domain.Errors.DomainException)
        {
            return Fail($"número de serie inválido: {e.Message}");
        }

        InstrumentConnection? connection = null;
        if (input.Connection is not null)
        {
            connection = InstrumentOutputDto.ParseConnection(input.Connection);
            if (connection is null) return Fail($"forma de conexión desconocida: {input.Connection}");
        }

        var now = _time.GetUtcNow();
        var existing = await _instruments.FindBySerialAsync(serial.AsString, ct);
        var created = existing is null;

        Instrument instrument;
        if (existing is null)
        {
            if (string.IsNullOrWhiteSpace(input.AnalyzerType))
                return Fail("para dar de alta un equipo hace falta el tipo (analyzerType)");
            // un equipo cargado a mano todavia no se vio nunca: "ultima vez visto" queda en el origen del tiempo
            instrument = new Instrument(
                serial, input.AnalyzerType.Trim(), lastIp: null, firmware: null,
                firstSeenAt: now, lastSeenAt: DateTimeOffset.UnixEpoch,
                alias: null, totalSamples: 0, enabled: true);
        }
        else
        {
            instrument = existing;
            if (input.AnalyzerType is not null)
            {
                if (string.IsNullOrWhiteSpace(input.AnalyzerType)) return Fail("el tipo no puede quedar vacío");
                instrument.AnalyzerType = input.AnalyzerType.Trim();
            }
        }

        if (input.Alias is not null) instrument.SetAlias(input.Alias);
        if (input.Enabled is { } enabled) instrument.Enabled = enabled;
        if (connection is { } conn) instrument.Connection = conn;
        if (input.Notes is not null) instrument.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        if (input.Ip is not null) instrument.LastIp = string.IsNullOrWhiteSpace(input.Ip) ? null : input.Ip.Trim();

        if (input.PollPort is { } port)
        {
            if (port is < 1 or > 65535) return Fail("el puerto de consulta tiene que estar entre 1 y 65535");
            instrument.PollPort = port;
        }
        if (input.PollIntervalMs is { } interval)
        {
            if (interval is < 200 or > 60_000) return Fail("el intervalo de consulta tiene que estar entre 200 y 60000 milisegundos");
            instrument.PollIntervalMs = interval;
        }
        if (input.PollReadResults is { } read) instrument.PollReadResults = read;
        if (input.PollAckResults is { } ack) instrument.PollAckResults = ack;

        await _instruments.SaveAsync(instrument, ct);
        // si se esta consultando a los equipos, que tome el cambio
        _listeners.RefreshPoll();
        return new SaveInstrumentResult(true, Array.Empty<string>(), created, InstrumentOutputDto.FromEntity(instrument, now,
            TimeSpan.FromSeconds(_config.Snapshot().General.OnlineThresholdSeconds)));
    }

    private static SaveInstrumentResult Fail(string error) => new(false, new[] { error }, false, null);
}
