using System.Net;
using System.Net.Sockets;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Network;

// Un conector es UNA forma de recibir datos de los equipos: abre sus puertos,
// recibe y entrega cada mensaje al caso de uso que corresponde. No sabe
// interpretar mensajes: eso lo hacen los plugins.
//
// Para sumar una forma nueva de comunicarse (por ejemplo, preguntarle al equipo
// por TCP 8825) se escribe otra clase que cumpla este contrato y se la agrega en
// ListenerManager. No hay que tocar los conectores que ya existen.
public interface IConnector
{
    // a que forma de conexion del catalogo corresponde
    InstrumentConnection Kind { get; }

    bool Running { get; }

    // por que no arranco la ultima vez; null si arranco bien o nunca se intento
    string? LastError { get; }

    // abre los puertos y empieza a recibir. Si ya esta corriendo no hace nada.
    // Si un puerto no se puede abrir, no arranca y deja el motivo en LastError.
    void Start();

    // deja de recibir y cierra los puertos. Si ya esta detenido no hace nada.
    void Stop();
}

// base comun: el arranque, la detencion y el registro del error
public abstract class ConnectorBase : IConnector
{
    private readonly Lock _gate = new();
    private CancellationTokenSource? _cts;
    private Task[] _tasks = Array.Empty<Task>();

    protected NetLog? Log { get; }

    protected ConnectorBase(NetLog? log) => Log = log;

    public abstract InstrumentConnection Kind { get; }

    public bool Running { get { lock (_gate) return _cts is not null; } }

    public string? LastError { get; private set; }

    // abre los puertos (lanza si alguno no se puede abrir) y devuelve los
    // trabajos que quedan corriendo hasta que se cancele el token
    protected abstract Task[] Open(CancellationToken ct);

    public void Start()
    {
        lock (_gate)
        {
            if (_cts is not null) return;
            var cts = new CancellationTokenSource();
            try
            {
                _tasks = Open(cts.Token);
                _cts = cts;
                LastError = null;
            }
            catch (Exception e) when (e is SocketException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                cts.Cancel();
                cts.Dispose();
                LastError = e.Message;
                Log?.Invoke($"{Kind}: no se pudo arrancar: {e.Message}", NetLogLevel.Error);
            }
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cts;
        Task[] tasks;
        lock (_gate)
        {
            cts = _cts;
            tasks = _tasks;
            _cts = null;
            _tasks = Array.Empty<Task>();
        }
        if (cts is null) return;

        cts.Cancel();
        foreach (var task in tasks)
        {
            try { task.GetAwaiter().GetResult(); } catch { /* ya se esta deteniendo */ }
        }
        cts.Dispose();
    }
}

// LIMS Ethernet: el equipo avisa por UDP, el programa le responde a que
// direccion y puerto TCP mandar, y el equipo manda el resultado por TCP.
public sealed class LimsEthernetConnector : ConnectorBase
{
    private readonly IConfigStore _config;
    private readonly HandleBeaconUseCase _handleBeacon;
    private readonly ReceiveSampleUseCase _receiveSample;
    private readonly IHostInfo _host;
    private readonly MarkInstrumentSeenUseCase? _markSeen;

    // algo a revisar sobre la direccion que se anuncia a los equipos; null si esta bien
    public string? Warning { get; private set; }

    public LimsEthernetConnector(
        IConfigStore config,
        HandleBeaconUseCase handleBeacon,
        ReceiveSampleUseCase receiveSample,
        NetLog? log = null,
        IHostInfo? host = null,
        MarkInstrumentSeenUseCase? markSeen = null) : base(log)
    {
        _markSeen = markSeen;
        _config = config;
        _handleBeacon = handleBeacon;
        _receiveSample = receiveSample;
        _host = host ?? new PacCollector.Infrastructure.Platform.HostInfo();
    }

    public override InstrumentConnection Kind => InstrumentConnection.LimsEthernet;

    // los puertos con los que arranco la ultima vez (los de la configuracion de ese momento)
    public ushort UdpPort { get; private set; } = 3000;
    public ushort TcpPort { get; private set; } = 9980;

    protected override Task[] Open(CancellationToken ct)
    {
        var general = _config.Snapshot().General;
        var udpBind = new IPEndPoint(IPAddress.Any, general.LimsUdpPort);
        var tcpBind = new IPEndPoint(IPAddress.Any, general.LimsTcpPort);

        // se abren los dos puertos antes de empezar: si uno falla, no queda el otro a medias
        var listener = new TcpListener(tcpBind);
        listener.Start();
        UdpClient udpClient;
        try
        {
            udpClient = new UdpClient(udpBind);
            try { udpClient.EnableBroadcast = true; } catch { /* best-effort */ }
        }
        catch
        {
            listener.Stop();
            throw;
        }

        UdpPort = general.LimsUdpPort;
        TcpPort = general.LimsTcpPort;

        var udp = new UdpServer(udpBind, general.SelectedIp, general.LimsTcpPort, _handleBeacon, Log);
        var tcp = new TcpServer(tcpBind, _receiveSample, Log, general.LimsReadTimeoutMs, general.MaxMessageBytes, general.ShutdownGraceMs, _markSeen);

        Warning = AnnouncedAddressCheck.Check(general.SelectedIp, _host.ListLocalIps());
        if (Warning is not null) Log?.Invoke($"AVISO: {Warning}", NetLogLevel.Warn);

        return new[]
        {
            Task.Run(async () => { using (udpClient) await udp.RunAsync(udpClient, ct); }),
            Task.Run(() => tcp.RunAsync(listener, ct)),
        };
    }
}

// recepcion por impresion: el equipo cree que el programa es una impresora
public sealed class PrintConnector : ConnectorBase
{
    private readonly IConfigStore _config;
    private readonly ReceivePrintUseCase _receivePrint;
    private readonly MarkInstrumentSeenUseCase? _markSeen;

    public PrintConnector(IConfigStore config, ReceivePrintUseCase receivePrint, NetLog? log = null,
        MarkInstrumentSeenUseCase? markSeen = null) : base(log)
    {
        _markSeen = markSeen;
        _config = config;
        _receivePrint = receivePrint;
    }

    public override InstrumentConnection Kind => InstrumentConnection.Print;

    public ushort Port { get; private set; } = 631;

    // los puertos adicionales que quedaron abiertos (vacio si no hay, o si esta detenido)
    public IReadOnlyList<ushort> ExtraPorts { get; private set; } = Array.Empty<ushort>();

    protected override Task[] Open(CancellationToken ct)
    {
        var general = _config.Snapshot().General;
        var ports = new List<ushort> { general.PrintPort };
        foreach (var extra in general.PrintExtraPorts ?? new List<int>())
            if (extra is >= 1 and <= 65535 && !ports.Contains((ushort)extra)) ports.Add((ushort)extra);

        // Se abren todos antes de atender ninguno: si uno esta ocupado, no queda la
        // recepcion a medias, con unos puertos abiertos y otros no.
        var listeners = new List<(IPEndPoint Bind, TcpListener Listener)>();
        try
        {
            foreach (var port in ports)
            {
                var bind = new IPEndPoint(IPAddress.Any, port);
                var listener = new TcpListener(bind);
                try
                {
                    listener.Start();
                }
                catch (SocketException e)
                {
                    throw new InvalidOperationException($"no se pudo abrir el puerto de impresión {port}: {e.Message}", e);
                }
                listeners.Add((bind, listener));
            }
        }
        catch
        {
            foreach (var (_, opened) in listeners) opened.Stop();
            throw;
        }

        Port = ports[0];
        ExtraPorts = ports.Skip(1).ToArray();

        // un servidor por puerto; todos entregan al mismo caso de uso
        return listeners
            .Select(l =>
            {
                var bind = l.Bind;
                var print = new PrintServer(bind, _receivePrint, Log, general.PrintReadTimeoutMs, general.PrintIdleGapMs, general.ShutdownGraceMs, general.MaxMessageBytes, _markSeen);
                return Task.Run(() => print.RunAsync(l.Listener, ct));
            })
            .ToArray();
    }
}
