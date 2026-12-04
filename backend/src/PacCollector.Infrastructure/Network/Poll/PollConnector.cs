using System.Diagnostics;
using System.Text;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Network.Poll;

// Conector POR CONSULTA: aca el programa es el que llama. Abre una conexion con
// cada equipo del catalogo que tenga esa forma de conexion, le pregunta el estado
// cada tanto y, si el equipo dice que tiene un resultado nuevo, se lo pide.
//
// Este conector no sabe de ningun equipo en particular. Lo propio de cada tipo
// (la etiqueta de sus mensajes, donde viene la serie, como avisa que hay un
// resultado) esta en un IPollProtocol; los que trae el programa estan en
// PollProtocols.Builtin. Hoy hay uno: el del equipo de destilacion (TCP 8825, XML).
//
// LO UNICO QUE SE LE MANDA AL EQUIPO son dos pedidos de lectura:
//   "Get PollStatus"  y  "Get Result"
// y, solo a los equipos que lo necesitan y lo tienen encendido, la confirmacion:
//   "Set ResultAck"
// Un protocolo que traiga cualquier otro pedido se rechaza al armar el conector.
//
// Pedir el resultado tiene un efecto en el equipo: el OptiDist lo da por entregado.
// Si otro programa (el LIMS del fabricante) tambien lo esta esperando, no lo va a
// recibir. Por eso cada equipo tiene la opcion "leer resultados", apagada de
// fabrica: con ella apagada solo se mira el estado.
//
// El OptiFlash no lo da por entregado: sigue ofreciendo el mismo resultado hasta
// que se le confirma. Para eso esta la opcion "confirmar los resultados", tambien
// apagada de fabrica. Con ella apagada el resultado se pide una vez y no se vuelve
// a pedir mientras el aviso del equipo no cambie (ver DevicePoller).
public sealed class PollConnector : ConnectorBase
{
    // el protocolo de consulta de cada tipo de equipo, por tipo
    private readonly Dictionary<string, IPollProtocol> _protocols;

    // tipos de equipo para los que hay protocolo de consulta
    public IReadOnlyCollection<string> SupportedTypes => _protocols.Keys;

    private readonly IConfigStore _config;
    private readonly IInstrumentRepository _instruments;
    private readonly ReceivePollResultUseCase _receive;
    private readonly Lock _statesGate = new();
    private Dictionary<string, PollDeviceState> _states = new(StringComparer.OrdinalIgnoreCase);

    public PollConnector(
        IConfigStore config,
        IInstrumentRepository instruments,
        ReceivePollResultUseCase receive,
        NetLog? log = null,
        IEnumerable<IPollProtocol>? protocols = null) : base(log)
    {
        _protocols = new Dictionary<string, IPollProtocol>(StringComparer.OrdinalIgnoreCase);
        foreach (var protocol in protocols ?? PollProtocols.Builtin)
        {
            PollProtocols.EnsureKnownRequests(protocol);   // solo los pedidos permitidos
            _protocols[protocol.AnalyzerType] = protocol;
        }
        _config = config;
        _instruments = instruments;
        _receive = receive;
    }

    public override InstrumentConnection Kind => InstrumentConnection.Poll;

    // estado de cada equipo que se esta consultando
    public IReadOnlyList<PollDeviceStatus> Devices
    {
        get
        {
            lock (_statesGate)
                return _states.Values.Select(s => s.Snapshot()).OrderBy(s => s.Serial, StringComparer.Ordinal).ToList();
        }
    }

    protected override Task[] Open(CancellationToken ct)
    {
        var general = _config.Snapshot().General;
        var all = _instruments.ListAllAsync(ct).GetAwaiter().GetResult();

        var states = new Dictionary<string, PollDeviceState>(StringComparer.OrdinalIgnoreCase);
        var tasks = new List<Task>();
        foreach (var instrument in all)
        {
            if (instrument.Connection != InstrumentConnection.Poll || !instrument.Enabled) continue;

            var state = new PollDeviceState(instrument.Serial.AsString, instrument.LastIp, instrument.Alias);
            states[state.Serial] = state;

            if (string.IsNullOrWhiteSpace(instrument.LastIp))
            {
                state.SetError("el equipo no tiene direccion cargada en el catalogo");
                continue;
            }
            if (!_protocols.TryGetValue(instrument.AnalyzerType, out var protocol))
            {
                state.SetError($"no hay protocolo de consulta para el tipo {instrument.AnalyzerType}");
                continue;
            }

            var device = new PollDevice(
                Serial: instrument.Serial.AsString,
                Ip: instrument.LastIp.Trim(),
                Port: instrument.PollPort,
                ReadResults: instrument.PollReadResults,
                IntervalMs: instrument.PollIntervalMs,
                AckResults: instrument.PollAckResults);
            var poller = new DevicePoller(protocol, device, general.PollConnectTimeoutMs, general.PollReceiveTimeoutMs,
                general.PollReconnectDelayMs,
                (resultXml, ip, token) => OnResultAsync(protocol, resultXml, ip, token),
                state, Log, general.MaxMessageBytes);
            tasks.Add(Task.Run(() => poller.RunAsync(ct), ct));
        }

        lock (_statesGate) _states = states;
        Log?.Invoke($"[poll] {tasks.Count} equipo(s) en consulta, {states.Count - tasks.Count} sin poder consultarse");
        return tasks.ToArray();
    }

    private Task<ProcessOutcome> OnResultAsync(IPollProtocol protocol, string resultXml, string ip, CancellationToken ct)
        // el resultado ya se le pidio al equipo, que lo da por entregado: el guardado no se
        // corta aunque en ese momento se este deteniendo la consulta
        => _receive.ExecuteAsync(Encoding.UTF8.GetBytes(resultXml), protocol.AnalyzerType, ip, CancellationToken.None);
}

// AckResults: confirmarle al equipo cada resultado guardado (solo si su protocolo tiene confirmacion)
public sealed record PollDevice(string Serial, string Ip, int Port, bool ReadResults, int IntervalMs, bool AckResults = false);

// lo que se sabe en este momento de un equipo en consulta
public sealed class PollDeviceState
{
    private readonly Lock _lock = new();
    private bool _connected;
    private string? _lastError;
    private DateTimeOffset? _lastSeenAt;
    private string? _statusText;
    private bool _pendingResult;
    private string? _lastSampleId;
    private DateTimeOffset? _lastResultAt;

    public PollDeviceState(string serial, string? ip, string? alias)
    {
        Serial = serial;
        Ip = ip;
        Alias = alias;
    }

    public string Serial { get; }
    public string? Ip { get; }
    public string? Alias { get; }
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Serial : Alias;

    public void SetConnecting() { lock (_lock) { _connected = false; _lastError = null; } }

    public void SetStatus(string statusText, bool pendingResult)
    {
        lock (_lock)
        {
            _connected = true;
            _lastError = null;
            _statusText = statusText;
            _pendingResult = pendingResult;
            _lastSeenAt = DateTimeOffset.UtcNow;
        }
    }

    public void SetError(string error) { lock (_lock) { _connected = false; _lastError = error; } }

    public void SetStopped() { lock (_lock) _connected = false; }

    public void SetLastResult(string sampleId)
    {
        lock (_lock) { _lastSampleId = sampleId; _lastResultAt = DateTimeOffset.UtcNow; }
    }

    public PollDeviceStatus Snapshot()
    {
        lock (_lock)
            return new PollDeviceStatus(Serial, Ip, _connected, _lastError, _lastSeenAt, _statusText,
                _pendingResult, _lastSampleId, _lastResultAt);
    }
}

// consulta a UN equipo: conecta, pregunta el estado cada tanto y pide el resultado
// solo si el equipo avisa que hay uno nuevo y la lectura esta permitida. Sirve
// para cualquier tipo de equipo: lo propio de cada uno se lo da su protocolo.
//
// DOS REGLAS PARA LOS EQUIPOS QUE NO DAN EL RESULTADO POR ENTREGADO (el OptiFlash):
//
// 1. No repetir el pedido. Un resultado se pide una vez. Si el equipo sigue avisando
//    lo mismo (la "firma" del aviso no cambio), no se le vuelve a pedir: es el que
//    ya se pidio. Se vuelve a pedir cuando la firma cambia o, por las dudas, cada
//    SameResultRecheck. Sin esta regla el mismo resultado se pedia varias veces por
//    segundo (1.257 veces en la prueba del 3/12/2026).
//
// 2. Confirmar. Si el equipo tiene encendida "confirmar los resultados" y el
//    resultado quedo guardado (recien o de antes), se le manda "Set ResultAck". El
//    equipo deja de ofrecerlo y, si tiene otro en espera, lo ofrece: por eso despues
//    de confirmar se vuelve a preguntar enseguida. Si lo que entrega despues de la
//    confirmacion es otra vez lo mismo, no se insiste (vale la regla 1).
public sealed class DevicePoller
{
    // cada cuanto se vuelve a pedir un resultado que el equipo sigue ofreciendo sin cambios
    public const int DefaultSameResultRecheckMs = 5 * 60 * 1000;

    // cuantos resultados repetidos seguidos se confirman antes de frenar: evita un ciclo
    // sin fin con un equipo que ofrece una y otra vez resultados que ya estan guardados
    private const int MaxRepeatedInARow = 20;

    private readonly IPollProtocol _protocol;
    private readonly PollDevice _device;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _receiveTimeout;
    private readonly TimeSpan _reconnectDelay;
    private readonly TimeSpan _sameResultRecheck;
    private readonly Func<string, string, CancellationToken, Task<ProcessOutcome>> _onResult;
    private readonly PollDeviceState _state;
    private readonly NetLog? _log;
    private readonly int _maxMessageBytes;

    // la firma del aviso con el que se pidio el ultimo resultado, y cuando. Se conserva
    // aunque se corte la conexion: al volver, el equipo ofrece lo mismo.
    private string? _askedMarker;
    private long _askedAt;
    // la muestra del ultimo resultado que se le confirmo al equipo
    private string? _ackedSampleId;
    private int _repeatedInARow;

    public DevicePoller(
        IPollProtocol protocol,
        PollDevice device,
        int connectTimeoutMs,
        int receiveTimeoutMs,
        int reconnectDelayMs,
        Func<string, string, CancellationToken, Task<ProcessOutcome>> onResult,
        PollDeviceState state,
        NetLog? log = null,
        int maxMessageBytes = XmlPollClient.DefaultMaxMessageBytes,
        int sameResultRecheckMs = DefaultSameResultRecheckMs)
    {
        _protocol = protocol;
        _maxMessageBytes = maxMessageBytes;
        _device = device;
        _connectTimeout = TimeSpan.FromMilliseconds(Math.Clamp(connectTimeoutMs, 500, 60_000));
        _receiveTimeout = TimeSpan.FromMilliseconds(Math.Clamp(receiveTimeoutMs, 500, 120_000));
        _reconnectDelay = TimeSpan.FromMilliseconds(Math.Clamp(reconnectDelayMs, 200, 300_000));
        _sameResultRecheck = TimeSpan.FromMilliseconds(Math.Max(sameResultRecheckMs, 200));
        _onResult = onResult;
        _state = state;
        _log = log;
    }

    // se le confirma el resultado a este equipo: lo necesita su tipo y esta encendido en el catalogo
    private string? AckRequest => _device.AckResults ? _protocol.AckRequest : null;

    public async Task RunAsync(CancellationToken ct)
    {
        var pollInterval = Math.Clamp(_device.IntervalMs, 200, 60_000);
        var name = _state.DisplayName;
        // el ultimo error registrado: mientras el equipo siga apagado, el mismo error se
        // repite en cada reintento y no hace falta escribirlo de nuevo
        string? lastLoggedError = null;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                _state.SetConnecting();
                _log?.Invoke($"[poll] {name}: conectando a {_device.Ip}:{_device.Port}",
                    lastLoggedError is null ? NetLogLevel.Info : NetLogLevel.Debug);
                await using var client = await XmlPollClient.ConnectAsync(_device.Ip, _device.Port, _protocol.RootTag, _connectTimeout, ct, _maxMessageBytes);
                _log?.Invoke($"[poll] {name}: conectado");
                lastLoggedError = null;

                var pendingLogged = false;
                var sameLogged = false;
                while (!ct.IsCancellationRequested)
                {
                    var statusXml = await client.SendReceiveAsync(_protocol.StatusRequest, _receiveTimeout, ct);
                    var status = _protocol.ReadStatus(statusXml);

                    // si en esa direccion contesta otro equipo, no se le pide nada mas
                    if (!string.Equals(status.SerialNumber, _device.Serial, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            $"en {_device.Ip} contesto el equipo '{status.SerialNumber}', no '{_device.Serial}'");

                    _state.SetStatus(status.StatusText, status.HasNewResult);

                    if (!status.HasNewResult)
                    {
                        pendingLogged = false;
                        sameLogged = false;
                        _askedMarker = null;     // el equipo ya no ofrece nada: lo proximo es nuevo
                        _repeatedInARow = 0;
                    }
                    else if (!_device.ReadResults)
                    {
                        if (!pendingLogged)
                        {
                            _log?.Invoke($"[poll] {name}: hay un resultado nuevo, pero la lectura de resultados esta apagada para este equipo");
                            pendingLogged = true;
                        }
                    }
                    else if (AlreadyAsked(status))
                    {
                        // regla 1: es el resultado que ya se pidio
                        if (!sameLogged)
                        {
                            _log?.Invoke($"[poll] {name}: el equipo sigue ofreciendo el resultado que ya se le pidio; no se vuelve a pedir "
                                + $"hasta que su aviso cambie (se revisa cada {_sameResultRecheck.TotalMinutes:0.#} min)"
                                + (_protocol.AckRequest is not null && !_device.AckResults
                                    ? ". Este equipo deja de ofrecerlo cuando se le confirma: la opcion \"confirmar los resultados\" esta apagada"
                                    : string.Empty),
                                NetLogLevel.Warn);
                            sameLogged = true;
                        }
                    }
                    else
                    {
                        var resultXml = await client.SendReceiveAsync(_protocol.ResultRequest, _receiveTimeout, ct);
                        _askedMarker = status.ResultMarker;
                        _askedAt = Stopwatch.GetTimestamp();
                        sameLogged = false;

                        ProcessOutcome? outcome = null;
                        string? sampleId = null;
                        try
                        {
                            outcome = await _onResult(resultXml, _device.Ip, ct);
                            sampleId = _protocol.ReadSampleId(resultXml);
                            _state.SetLastResult(sampleId);
                            _log?.Invoke($"[poll] {name}: resultado {Describe(outcome.Value)}");
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            // el XML ya quedo guardado como mensaje original, con el motivo
                            _log?.Invoke($"[poll] {name}: no se pudo procesar el resultado: {ex.GetType().Name}: {ex.Message}", NetLogLevel.Error);
                        }

                        // regla 2: se confirma solo lo que quedo guardado, recien o de antes
                        if (outcome is ProcessOutcome.Saved or ProcessOutcome.AlreadyStored && AckRequest is { } ack)
                        {
                            var repeated = outcome == ProcessOutcome.AlreadyStored;
                            _repeatedInARow = repeated ? _repeatedInARow + 1 : 0;
                            // lo confirmado volvio igual, o ya van demasiados repetidos: no se insiste
                            var stuck = repeated
                                && (string.Equals(sampleId, _ackedSampleId, StringComparison.Ordinal) || _repeatedInARow > MaxRepeatedInARow);

                            // si la confirmacion falla (se corta, no contesta) se reconecta; se vuelve a
                            // intentar cuando el resultado se pida de nuevo
                            try
                            {
                                await client.SendReceiveAsync(ack, _receiveTimeout, ct);
                            }
                            catch (TimeoutException)
                            {
                                throw new TimeoutException("el equipo no contesto la confirmacion del resultado (Set ResultAck)");
                            }
                            _ackedSampleId = sampleId;

                            if (stuck)
                                _log?.Invoke($"[poll] {name}: se le confirmo otra vez el resultado de la muestra \"{sampleId}\" y lo sigue ofreciendo; "
                                    + "no se insiste hasta que su aviso cambie", NetLogLevel.Warn);
                            else
                            {
                                _log?.Invoke($"[poll] {name}: resultado de la muestra \"{sampleId}\" confirmado al equipo (Set ResultAck)");
                                _askedMarker = null;   // puede tener otro en espera: se le vuelve a preguntar
                            }
                        }

                        if (outcome is not null) continue;   // volver a preguntar el estado enseguida
                    }

                    await Task.Delay(pollInterval, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _state.SetError(ex.Message);
                _log?.Invoke($"[poll] {name}: {ex.Message}; reintento cada {_reconnectDelay.TotalSeconds:0.#}s",
                    ex.Message == lastLoggedError ? NetLogLevel.Debug : NetLogLevel.Warn);
                lastLoggedError = ex.Message;
                try { await Task.Delay(_reconnectDelay, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
        _state.SetStopped();
    }

    // true si el equipo ofrece lo mismo que cuando se le pidio el ultimo resultado, y
    // todavia no paso el plazo para revisarlo de nuevo
    private bool AlreadyAsked(PollStatusReading status)
        => _askedMarker is not null
           && string.Equals(_askedMarker, status.ResultMarker, StringComparison.Ordinal)
           && Stopwatch.GetElapsedTime(_askedAt) < _sameResultRecheck;

    private static string Describe(ProcessOutcome outcome) => outcome switch
    {
        ProcessOutcome.Saved => "guardado",
        ProcessOutcome.AlreadyStored => "repetido: ya estaba guardado",
        _ => "sin guardar (el motivo queda en el mensaje original)",
    };
}
