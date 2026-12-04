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

    // true si el programa corre dentro de un contenedor (Docker). Ahi las placas
    // de red que ve son las del contenedor, no las de la PC.
    bool InContainer();

    // La carpeta que el contenedor comparte con la PC donde corre (en Docker, "/export").
    // Lo que se escribe afuera de ella queda adentro del contenedor: desde la PC no se ve,
    // y se pierde si el contenedor se vuelve a crear. null si el programa no corre dentro
    // de un contenedor.
    string? SharedFolder();

    // true si esa direccion de origen no es la de un equipo sino una compartida:
    // en Docker Desktop todo lo que entra de afuera llega desde la direccion
    // interna del contenedor (su puerta de enlace), sea del equipo que sea. Una
    // direccion asi no sirve para reconocer a un equipo ni para mostrarla como suya.
    bool IsSharedSourceAddress(string? ip);
}
