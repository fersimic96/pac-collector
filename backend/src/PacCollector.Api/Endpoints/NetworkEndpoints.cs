using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public static class NetworkEndpoints
{
    public static void MapNetworkEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/network/local-ips", (GetNetworkInfoUseCase uc) => Results.Ok(uc.LocalIps()));

        app.MapGet("/api/network/interfaces", (GetNetworkInfoUseCase uc) => Results.Ok(uc.Interfaces()));
    }
}
