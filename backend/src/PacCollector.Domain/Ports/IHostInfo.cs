namespace PacCollector.Domain.Ports;

// una direccion IPv4 de una placa de red de la maquina donde corre el programa.
// Si una placa tiene varias direcciones, hay una entrada por cada una.
public sealed record NetInterface(
    string Name,
    string Ip,
    string Netmask,
    int PrefixLen,
    bool IsLinkLocal);

// contrato para consultar datos de la maquina donde corre el programa.
// La implementacion (que le pregunta al sistema operativo) vive en Infrastructure.
public interface IHostInfo
{
    // "windows", "macos", "linux" o "unknown"
    string OsPlatform();

    // direcciones IPv4 de las placas activas, sin la de loopback
    IReadOnlyList<string> ListLocalIps();

    // direcciones IPv4 de las placas activas, con mascara
    IReadOnlyList<NetInterface> ListInterfaces();
}
