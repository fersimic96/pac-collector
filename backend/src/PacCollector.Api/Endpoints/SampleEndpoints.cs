using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public sealed record SampleSearchRequest(
    string? Serial,
    string? Program,
    string? Operator,
    DateTimeOffset? From,
    DateTimeOffset? To,
    uint Offset = 0,
    uint Limit = 50,
    string? AnalyzerType = null,
    string? SortBy = null,
    bool Descending = true,
    string? CorrectionStatus = null);

public static class SampleEndpoints
{
    public static void MapSampleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/samples/{uuid}", async (string uuid, GetSampleUseCase uc, CancellationToken ct) =>
        {
            var sample = await uc.ExecuteAsync(uuid, ct);
            return sample is null
                ? Results.NotFound(new { error = "sample not found", uuid })
                : Results.Ok(sample);
        });

        // vuelve a intentar la exportacion de las muestras guardadas que quedaron sin exportar
        app.MapPost("/api/samples/retry-exports", async (RetryExportsUseCase uc, CancellationToken ct) =>
            Results.Ok(await uc.ExecuteAsync(ct)));

        // vuelve a interpretar las muestras guardadas desde sus mensajes originales.
        // Para despues de corregir como se lee un dato. No reexporta ni borra muestras.
        app.MapPost("/api/samples/reinterpret", async (ReinterpretSamplesUseCase uc, CancellationToken ct) =>
            Results.Ok(await uc.ExecuteAsync(ct)));

        app.MapPost("/api/samples/search", async (SampleSearchRequest req, ListSamplesUseCase uc, CancellationToken ct) =>
        {
            var filters = new SampleFiltersInput(
                Serial: req.Serial,
                Program: req.Program,
                Operator: req.Operator,
                From: req.From,
                To: req.To,
                AnalyzerType: req.AnalyzerType,
                SortBy: req.SortBy,
                Descending: req.Descending,
                CorrectionStatus: req.CorrectionStatus);
            var page = await uc.ExecuteAsync(filters, req.Offset, req.Limit, ct);
            return Results.Ok(page);
        });
    }
}
