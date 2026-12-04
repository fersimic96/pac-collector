// ══════════════════════════════════════════════════════════════════════════════
// ★ ListenerManager — EL ORQUESTADOR DE LA RED ★
//
// Tiene la lista de CONECTORES (las formas de recibir datos de los equipos) y
// los arranca y detiene en caliente, sin reiniciar el programa.
//
// CADENA COMPLETA:
//   Program.cs → AutoStartReceptionUseCase → ListenerManager.StartLims()
//       → LimsEthernetConnector.Start() → abre UDP y TCP → UdpServer + TcpServer en segundo plano
//
// Hoy hay dos conectores (ver Connectors.cs): LIMS Ethernet (red) y Print
// (impresión). Los puertos y los tiempos salen de la configuración.
// ══════════════════════════════════════════════════════════════════════════════
// LEYENDA:  [C#] = palabra del lenguaje   [.NET] = de Microsoft   [NUESTRO] = nuestro
// ══════════════════════════════════════════════════════════════════════════════
using PacCollector.Application.UseCases;   // [NUESTRO] los use cases que recibe cada conector
using PacCollector.Domain.Ports;           // [NUESTRO] IListenerControl (el contrato que cumple esta clase), IConfigStore
using PacCollector.Infrastructure.Network.Poll;   // [NUESTRO] el conector por consulta

namespace PacCollector.Infrastructure.Network;

public sealed class ListenerManager : IListenerControl
{
    // ─── LOS CONECTORES ───────────────────────────────────────────────────────
    // Cada uno sabe abrir sus puertos y entregar lo que recibe al use case que
    // le pasaron. Esta clase ya no crea servidores ni conoce números de puerto.
    private readonly LimsEthernetConnector _lims;   // [NUESTRO] aviso UDP + resultado TCP
    private readonly PrintConnector _print;         // [NUESTRO] recepción por impresión
    private readonly PollConnector _poll;           // [NUESTRO] consulta: el programa llama al equipo

    public ListenerManager(
        IConfigStore config,                    // [NUESTRO] de acá salen la dirección anunciada, los puertos y los tiempos
        HandleBeaconUseCase handleBeacon,       // [NUESTRO] qué hacer con el aviso
        ReceiveSampleUseCase receiveSample,     // [NUESTRO] qué hacer con un resultado que llega por red
        ReceivePrintUseCase receivePrint,       // [NUESTRO] qué hacer con una impresión
        ReceivePollResultUseCase receivePoll,   // [NUESTRO] qué hacer con un resultado pedido al equipo
        IInstrumentRepository instruments,      // [NUESTRO] el catálogo: de ahí salen los equipos a consultar
        NetLog? log = null,             // [.NET] para loguear
        IHostInfo? host = null,                 // [NUESTRO] las direcciones de esta máquina, para revisar la que se anuncia
        MarkInstrumentSeenUseCase? markSeen = null)   // [NUESTRO] anota que un equipo dio señales de vida al conectarse
    {
        _lims = new LimsEthernetConnector(config, handleBeacon, receiveSample, log, host, markSeen);
        _print = new PrintConnector(config, receivePrint, log, markSeen);
        _poll = new PollConnector(config, instruments, receivePoll, log);
    }

    // todos los conectores, para quien necesite recorrerlos
    public IReadOnlyList<IConnector> Connectors => new IConnector[] { _lims, _print, _poll };

    // ─── ESTADO (lo lee la pantalla para mostrar "corriendo/detenido") ────────
    public bool LimsRunning => _lims.Running;
    public bool PrintRunning => _print.Running;

    // por qué no arrancó la última vez (por ejemplo, puerto ocupado); null si arrancó bien.
    // Antes un puerto ocupado quedaba escondido y la pantalla decía "corriendo".
    public string? LimsError => _lims.LastError;
    public string? PrintError => _print.LastError;

    // la dirección que se anuncia a los equipos no es de esta máquina (ver AnnouncedAddressCheck)
    public string? LimsWarning => _lims.Running ? _lims.Warning : null;

    // los puertos realmente abiertos (los de la última vez que arrancó cada conector)
    public ushort LimsUdpPort => _lims.UdpPort;
    public ushort LimsTcpPort => _lims.TcpPort;
    public ushort PrintPort => _print.Port;
    public IReadOnlyList<ushort> PrintExtraPorts => _print.Running ? _print.ExtraPorts : Array.Empty<ushort>();

    // ─── ARRANCAR Y PARAR ─────────────────────────────────────────────────────
    // Los llama AutoStartReceptionUseCase al iniciar, o la pantalla vía /api/listeners.
    public void StartLims() => _lims.Start();
    public void StopLims() => _lims.Stop();
    public void StartPrint() => _print.Start();
    public void StopPrint() => _print.Stop();

    // ─── CONSULTA A LOS EQUIPOS ───────────────────────────────────────────────
    public bool PollRunning => _poll.Running;
    public string? PollError => _poll.LastError;
    public IReadOnlyList<PollDeviceStatus> PollDevices => _poll.Devices;
    public void StartPoll() => _poll.Start();
    public void StopPoll() => _poll.Stop();

    // la lista de equipos se lee al arrancar: para tomar un cambio del catálogo hay que reiniciar
    public void RefreshPoll()
    {
        if (!_poll.Running) return;
        _poll.Stop();
        _poll.Start();
    }

    public void StopAll()
    {
        foreach (var connector in Connectors) connector.Stop();
    }
}
