using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public static class MessageEndpoints
{
    public static void MapMessageEndpoints(this IEndpointRouteBuilder app)
    {
        // ultimos mensajes recibidos. status opcional: received, processed, unknown,
        // parse_failed, duplicate, instrument_disabled, save_failed
        app.MapGet("/api/messages", async (uint? limit, string? status, ListRawMessagesUseCase uc, CancellationToken ct) =>
        {
            var list = await uc.ExecuteAsync(limit ?? 100, status, ct);
            return list is null
                ? Results.BadRequest(new { errors = new[] { $"estado desconocido: {status}" } })
                : Results.Ok(list);
        });

        // las ultimas lineas del registro de actividad (conexiones, muestras, avisos y
        // errores), para la pantalla Logs. after: el numero de la ultima linea que la
        // pantalla ya tiene; sin after, las ultimas "limit".
        app.MapGet("/api/activity", (long? after, int? limit, ListActivityUseCase uc) =>
            Results.Ok(uc.Execute(after ?? 0, limit ?? 500)));

        // el contenido original de un mensaje, tal como llego
        app.MapGet("/api/messages/{id:long}/content", async (long id, GetRawMessageContentUseCase uc, CancellationToken ct) =>
        {
            var bytes = await uc.ExecuteAsync(id, ct);
            return bytes is null
                ? Results.NotFound(new { error = "message not found", id })
                : Results.Bytes(bytes.Value.ToArray(), "application/octet-stream", $"mensaje-{id}.bin");
        });
    }
}
