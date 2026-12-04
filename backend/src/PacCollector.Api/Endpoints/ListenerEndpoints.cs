using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public static class ListenerEndpoints
{
    public static void MapListenerEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/server/status", async (GetServerStatusUseCase uc, CancellationToken ct) =>
            Results.Ok(await uc.ExecuteAsync(ct)));

        app.MapPost("/api/listeners/start", (StartReceptionUseCase uc) => Started(uc.Execute(ReceptionKind.Lims)));

        app.MapPost("/api/listeners/stop", (StopReceptionUseCase uc) =>
        {
            uc.Execute(ReceptionKind.Lims);
            return Results.NoContent();
        });

        app.MapPost("/api/print-listener/start", (StartReceptionUseCase uc) => Started(uc.Execute(ReceptionKind.Print)));

        app.MapPost("/api/print-listener/stop", (StopReceptionUseCase uc) =>
        {
            uc.Execute(ReceptionKind.Print);
            return Results.NoContent();
        });

        // consulta a los equipos del catalogo que usan la conexion por consulta
        app.MapPost("/api/poll-listener/start", (StartReceptionUseCase uc) => Started(uc.Execute(ReceptionKind.Poll)));

        app.MapPost("/api/poll-listener/stop", (StopReceptionUseCase uc) =>
        {
            uc.Execute(ReceptionKind.Poll);
            return Results.NoContent();
        });
    }

    // 204 si quedo corriendo; 409 con el motivo si no pudo arrancar (por ejemplo, puerto ocupado)
    private static IResult Started(string? error) => error is null
        ? Results.NoContent()
        : Results.Conflict(new { errors = new[] { error } });
}
