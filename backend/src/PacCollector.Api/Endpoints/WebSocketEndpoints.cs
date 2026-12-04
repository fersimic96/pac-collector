using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PacCollector.Application.Dtos;
using PacCollector.Domain.Ports;


namespace PacCollector.Api.Endpoints;

public static class WebSocketEndpoints
{
    public static void MapWebSocketEndpoints(this IEndpointRouteBuilder app)
    {
        app.Map("/api/events", async (HttpContext ctx, IEventSubscriber bus, CancellationToken serverShutdown) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var subscription = bus.Subscribe(out var reader);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, serverShutdown);

            try
            {
                await foreach (var evt in reader.ReadAllAsync(linked.Token))
                {
                    if (socket.State != WebSocketState.Open) break;
                    var payload = SerializeEvent(evt);
                    await socket.SendAsync(
                        new ArraySegment<byte>(payload),
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        linked.Token);
                }
            }
            catch (OperationCanceledException) { /* client/server bajaron */ }
            catch (WebSocketException) { /* client cerro abruptamente */ }
            finally
            {
                if (socket.State == WebSocketState.Open)
                {
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
                    catch { /* best-effort */ }
                }
            }
        });
    }

    // arma el aviso tal como viaja a la pantalla. Los nombres salen del contrato
    // (AppEventContract), no del nombre de las clases internas.
    public static byte[] SerializeEvent(DomainEvent evt)
        => JsonSerializer.SerializeToUtf8Bytes(AppEventContract.ToWire(evt), JsonOptions);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // los campos sin valor viajan como null, no se omiten: la forma del aviso es siempre la misma
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };
}
