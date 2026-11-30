using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public static class NetworkEndpoints
{
    public static void MapNetworkEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/network/local-ips", (GetNetworkInfoUseCase uc) => Results.Ok(uc.LocalIps()));

        app.MapGet("/api/network/interfaces", (GetNetworkInfoUseCase uc) => Results.Ok(uc.Interfaces()));

        // dónde corre el programa: dentro de un contenedor las placas de arriba son las del
        // contenedor, no las de la PC, y la pantalla lo tiene que decir
        app.MapGet("/api/network/environment", (GetNetworkInfoUseCase uc) => Results.Ok(uc.Environment()));
    }
}
