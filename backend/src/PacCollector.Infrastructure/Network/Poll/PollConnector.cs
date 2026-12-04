using System.Text;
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
// Un protocolo que traiga cualquier otro pedido se rechaza al armar el conector.
//
// Pedir el resultado tiene un efecto en el equipo: lo da por entregado. Si otro
// programa (el LIMS del fabricante) tambien lo esta esperando, no lo va a
// recibir. Por eso cada equipo tiene la opcion "leer resultados", apagada de
// fabrica: con ella apagada solo se mira el estado.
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
            PollProtocols.EnsureReadOnly(protocol);   // al equipo solo se le pregunta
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
                IntervalMs: instrument.PollIntervalMs);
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

    private Task<bool> OnResultAsync(IPollProtocol protocol, string resultXml, string ip, CancellationToken ct)
        // el resultado ya se le pidio al equipo, que lo da por entregado: el guardado no se
        // corta aunque en ese momento se este deteniendo la consulta
        => _receive.ExecuteAsync(Encoding.UTF8.GetBytes(resultXml), protocol.AnalyzerType, ip, CancellationToken.None);
}

public sealed record PollDevice(string Serial, string Ip, int Port, bool ReadResults, int IntervalMs);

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
public sealed class DevicePoller
{
    private readonly IPollProtocol _protocol;
    private readonly PollDevice _device;
    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _receiveTimeout;
    private readonly TimeSpan _reconnectDelay;
    private readonly Func<string, string, CancellationToken, Task<bool>> _onResult;
    private readonly PollDeviceState _state;
    private readonly NetLog? _log;
    private readonly int _maxMessageBytes;

    public DevicePoller(
        IPollProtocol protocol,
        PollDevice device,
        int connectTimeoutMs,
        int receiveTimeoutMs,
        int reconnectDelayMs,
        Func<string, string, CancellationToken, Task<bool>> onResult,
        PollDeviceState state,
        NetLog? log = null,
        int maxMessageBytes = XmlPollClient.DefaultMaxMessageBytes)
    {
        _protocol = protocol;
        _maxMessageBytes = maxMessageBytes;
        _device = device;
        _connectTimeout = TimeSpan.FromMilliseconds(Math.Clamp(connectTimeoutMs, 500, 60_000));
        _receiveTimeout = TimeSpan.FromMilliseconds(Math.Clamp(receiveTimeoutMs, 500, 120_000));
        _reconnectDelay = TimeSpan.FromMilliseconds(Math.Clamp(reconnectDelayMs, 200, 300_000));
        _onResult = onResult;
        _state = state;
        _log = log;
    }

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
                    }
                    else if (!_device.ReadResults)
                    {
                        if (!pendingLogged)
                        {
                            _log?.Invoke($"[poll] {name}: hay un resultado nuevo, pero la lectura de resultados esta apagada para este equipo");
                            pendingLogged = true;
                        }
                    }
                    else
                    {
                        var resultXml = await client.SendReceiveAsync(_protocol.ResultRequest, _receiveTimeout, ct);
                        try
                        {
                            var stored = await _onResult(resultXml, _device.Ip, ct);
                            _state.SetLastResult(_protocol.ReadSampleId(resultXml));
                            _log?.Invoke($"[poll] {name}: resultado {(stored ? "guardado" : "ya estaba o no se guardo")}");
                            continue;   // volver a preguntar el estado enseguida
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception ex) when (ex is not OutOfMemoryException)
                        {
                            // el XML ya quedo guardado como mensaje original, con el motivo
                            _log?.Invoke($"[poll] {name}: no se pudo procesar el resultado: {ex.GetType().Name}: {ex.Message}", NetLogLevel.Error);
                        }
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
}
