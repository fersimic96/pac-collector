namespace PacCollector.Domain.Ports;

// lo que se sabe en este momento de un equipo que se esta consultando
public sealed record PollDeviceStatus(
    string Serial,
    string? Ip,
    bool Connected,
    string? LastError,
    DateTimeOffset? LastSeenAt,
    string? StatusText,
    // el equipo avisa que tiene un resultado que todavia no se leyo
    bool PendingResult,
    string? LastSampleId,
    DateTimeOffset? LastResultAt);

// contrato para arrancar, parar y consultar la recepcion de datos de los equipos.
// "Lims" es la recepcion por red (aviso UDP + mensaje TCP); "Print" es la recepcion
// por impresion; "Poll" es la consulta, donde el programa llama al equipo.
// La implementacion (sockets, hilos) vive en Infrastructure.
public interface IListenerControl
{
    bool LimsRunning { get; }
    bool PrintRunning { get; }

    // por que no arranco la ultima vez (por ejemplo, puerto ocupado); null si arranco bien
    string? LimsError { get; }

    // algo que conviene revisar aunque la recepcion este andando (por ejemplo, la
    // direccion que se anuncia a los equipos no es de esta maquina); null si no hay nada
    string? LimsWarning { get; }
    string? PrintError { get; }

    // los puertos realmente abiertos
    ushort LimsUdpPort { get; }
    ushort LimsTcpPort { get; }
    ushort PrintPort { get; }
    // los puertos adicionales de impresion que estan abiertos
    IReadOnlyList<ushort> PrintExtraPorts { get; }

    // arrancar algo que ya esta corriendo, o parar algo detenido, no hace nada.
    // Si no se puede arrancar no lanza: queda detenido y el motivo en LimsError/PrintError.
    void StartLims();
    void StopLims();
    void StartPrint();
    void StopPrint();

    // conexion por consulta: el programa llama a los equipos del catalogo que la usan
    bool PollRunning { get; }
    string? PollError { get; }
    IReadOnlyList<PollDeviceStatus> PollDevices { get; }
    void StartPoll();
    void StopPoll();
    // vuelve a leer el catalogo, si la consulta esta corriendo (se llama al cambiar un equipo)
    void RefreshPoll();

    // detiene todo, esperando a que terminen las conexiones en curso. Se llama al cerrar el programa.
    void StopAll();
}
