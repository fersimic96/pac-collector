using PacCollector.Domain.Ports;

namespace PacCollector.Api.Endpoints;

public static class SystemEndpoints
{
    public static void MapSystemEndpoints(this IEndpointRouteBuilder app)
    {
        // un dato suelto, sin pasos: se lee directo del contrato
        app.MapGet("/api/system/platform", (IHostInfo host) =>
            Results.Ok(new { platform = host.OsPlatform() }));

        // "abrir la configuracion de red" se quito: el programa corre como servicio
        // (o dentro de un contenedor) y no puede abrir ventanas en la sesion del usuario.
    }
}
