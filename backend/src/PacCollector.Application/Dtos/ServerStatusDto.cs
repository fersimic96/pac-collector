namespace PacCollector.Application.Dtos;

// estado de la recepcion, tal como lo muestra la barra superior de la pantalla
public sealed record ServerStatusDto(
    string ServerIp,
    ushort TcpPort,
    ushort UdpPort,
    int InstrumentsCount,
    ulong SamplesToday,
    bool Running,
    bool PrintRunning,
    ushort PrintPort,
    // por que no arranco la recepcion la ultima vez (puerto ocupado, etc.); null si esta bien
    string? ListenerError,
    string? PrintListenerError,
    // algo a revisar aunque la recepcion este andando (direccion anunciada dudosa); null si no hay
    string? ListenerWarning,
    // conexion por consulta
    bool PollRunning,
    string? PollError,
    IReadOnlyList<PacCollector.Domain.Ports.PollDeviceStatus> PollDevices,
    // otros puertos donde tambien se reciben informes impresos
    IReadOnlyList<int>? PrintExtraPorts = null);
