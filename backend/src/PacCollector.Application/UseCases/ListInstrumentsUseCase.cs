using PacCollector.Application.Dtos;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.UseCases;

public sealed class ListInstrumentsUseCase
{
    private readonly IInstrumentRepository _instruments;
    private readonly TimeProvider _time;

    public ListInstrumentsUseCase(IInstrumentRepository instruments, TimeProvider time)
    {
        _instruments = instruments;
        _time = time;
    }

    public async Task<IReadOnlyList<InstrumentOutputDto>> ExecuteAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        var entities = await _instruments.ListAllAsync(ct);
        return entities.Select(i => InstrumentOutputDto.FromEntity(i, now)).ToList();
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
    string? Ip = null);

public sealed record SaveInstrumentResult(bool Ok, IReadOnlyList<string> Errors, bool Created, InstrumentOutputDto? Instrument);

// da de alta un equipo a mano, o cambia sus datos de catalogo. Es la unica
// operacion que modifica el tipo, el habilitado, la conexion y las notas.
public sealed class SaveInstrumentUseCase
{
    private readonly IInstrumentRepository _instruments;
    private readonly TimeProvider _time;

    public SaveInstrumentUseCase(IInstrumentRepository instruments, TimeProvider time)
    {
        _instruments = instruments;
        _time = time;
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

        await _instruments.SaveAsync(instrument, ct);
        return new SaveInstrumentResult(true, Array.Empty<string>(), created, InstrumentOutputDto.FromEntity(instrument, now));
    }

    private static SaveInstrumentResult Fail(string error) => new(false, new[] { error }, false, null);
}
