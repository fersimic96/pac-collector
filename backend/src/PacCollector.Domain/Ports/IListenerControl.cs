namespace PacCollector.Domain.Ports;

// contrato para arrancar, parar y consultar la recepcion de datos de los equipos.
// "Lims" es la recepcion por red (aviso UDP + mensaje TCP); "Print" es la recepcion
// por impresion. La implementacion (sockets, hilos) vive en Infrastructure.
public interface IListenerControl
{
    bool LimsRunning { get; }
    bool PrintRunning { get; }

    // por que no arranco la ultima vez (por ejemplo, puerto ocupado); null si arranco bien
    string? LimsError { get; }
    string? PrintError { get; }

    // los puertos realmente abiertos
    ushort LimsUdpPort { get; }
    ushort LimsTcpPort { get; }
    ushort PrintPort { get; }

    // arrancar algo que ya esta corriendo, o parar algo detenido, no hace nada.
    // Si no se puede arrancar no lanza: queda detenido y el motivo en LimsError/PrintError.
    void StartLims();
    void StopLims();
    void StartPrint();
    void StopPrint();
}
