using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

// el punto de muestreo que se le asigna a una muestra retenida. Sin PointId (o
// null) se la vuelve a pasar por las reglas de ahora, sin asignar nada.
public sealed record AssignSamplePointRequest(string? PointId);

// REGLAS DE CORRECCION por tipo de equipo, y la revision de muestras retenidas.
public static class CorrectionEndpoints
{
    public static void MapCorrectionEndpoints(this IEndpointRouteBuilder app)
    {
        // las reglas vigentes de todos los tipos de equipo que tienen
        app.MapGet("/api/corrections", (GetCorrectionRulesUseCase uc) => Results.Ok(uc.List()));

        app.MapGet("/api/corrections/{analyzerType}", (string analyzerType, GetCorrectionRulesUseCase uc) =>
            uc.Get(analyzerType) is { } rules
                ? Results.Ok(rules)
                : Results.NotFound(new { error = "ese tipo de equipo no tiene reglas de corrección", analyzerType }));

        // todas las versiones, de la mas nueva a la mas vieja
        app.MapGet("/api/corrections/{analyzerType}/history",
            async (string analyzerType, GetCorrectionRulesUseCase uc, CancellationToken ct) =>
                Results.Ok(await uc.HistoryAsync(analyzerType, ct)));

        // guarda las reglas como una version nueva. Con problemas, no guarda nada y los devuelve
        app.MapPut("/api/corrections/{analyzerType}",
            async (string analyzerType, CorrectionRuleSetDto rules, SaveCorrectionRulesUseCase uc, CancellationToken ct) =>
            {
                var result = await uc.ExecuteAsync(analyzerType, rules, ct);
                return result.Ok
                    ? Results.Ok(result.Saved)
                    : Results.BadRequest(new { error = "las reglas no se pueden guardar", errors = result.Errors });
            });

        // que harian estas reglas, sin guardarlas, con las ultimas muestras de ese tipo
        app.MapPost("/api/corrections/{analyzerType}/preview",
            async (string analyzerType, CorrectionRuleSetDto rules, PreviewCorrectionUseCase uc, CancellationToken ct, uint limit = 20) =>
                Results.Ok(await uc.ExecuteAsync(analyzerType, rules, limit, ct)));

        // asigna el punto de muestreo a una muestra retenida; si queda corregida, se exporta
        app.MapPost("/api/samples/{uuid}/sample-point",
            async (string uuid, AssignSamplePointRequest req, ReviewHeldSampleUseCase uc, CancellationToken ct) =>
            {
                var result = await uc.ExecuteAsync(uuid, req.PointId, ct);
                if (!result.Found) return Results.NotFound(new { error = "sample not found", uuid });
                return result.Ok
                    ? Results.Ok(result.Sample)
                    : Results.Conflict(new { error = result.Errors[0], errors = result.Errors });
            });
    }
}
