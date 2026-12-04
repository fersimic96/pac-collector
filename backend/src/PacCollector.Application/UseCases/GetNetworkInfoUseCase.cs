using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// donde corre el programa. InContainer: dentro de Docker; ahi las placas de red que ve
// el programa son las del contenedor, no las de la PC.
public sealed record NetworkEnvironment(string Platform, bool InContainer);

// datos de red de la maquina donde corre el programa, para la pantalla de
// diagnostico y para elegir que direccion anunciar a los equipos
public sealed class GetNetworkInfoUseCase
{
    private readonly IHostInfo _host;

    public GetNetworkInfoUseCase(IHostInfo host) => _host = host;

    public IReadOnlyList<string> LocalIps() => _host.ListLocalIps();

    public IReadOnlyList<NetInterface> Interfaces() => _host.ListInterfaces();

    public NetworkEnvironment Environment() => new(_host.OsPlatform(), _host.InContainer());
}
