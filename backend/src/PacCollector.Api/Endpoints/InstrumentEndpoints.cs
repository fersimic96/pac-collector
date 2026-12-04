using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public sealed record UpdateAliasRequest(string? Alias);

// datos de catalogo de un equipo. Lo que no viene (o viene null) no se toca.
public sealed record SaveInstrumentRequest(
    string? AnalyzerType,
    string? Alias,
    bool? Enabled,
    string? Connection,
    string? Notes,
    string? Ip,
    int? PollPort,
    int? PollIntervalMs,
    bool? PollReadResults,
    bool? PollAckResults = null);

// en cada campo: si no viene (o viene null) no se toca lo que habia; texto vacio lo borra.
// Format y Dir son los nombres cortos que manda hoy la pantalla; valen igual que
// HotFolderFormat y HotFolderDir.
public sealed record SetRouteRequest(
    string? HotFolderFormat,
    string? HotFolderDir,
    string? Alias,
    string? HotFolderTemplate,
    string? Format,
    string? Dir);

public static class InstrumentEndpoints
{
    public static void MapInstrumentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/instruments", async (ListInstrumentsUseCase uc, CancellationToken ct) =>
            Results.Ok(await uc.ExecuteAsync(ct)));

        // alta manual de un equipo, o cambio de sus datos de catalogo
        app.MapPut("/api/instruments/{serial}",
            async (string serial, SaveInstrumentRequest req, SaveInstrumentUseCase uc, CancellationToken ct) =>
            {
                var result = await uc.ExecuteAsync(new SaveInstrumentInput(
                    serial, req.AnalyzerType, req.Alias, req.Enabled, req.Connection, req.Notes, req.Ip,
                    req.PollPort, req.PollIntervalMs, req.PollReadResults, req.PollAckResults), ct);
                if (!result.Ok) return Results.BadRequest(new { errors = result.Errors });
                return result.Created
                    ? Results.Created($"/api/instruments/{Uri.EscapeDataString(serial)}", result.Instrument)
                    : Results.Ok(result.Instrument);
            });

        app.MapPatch("/api/instruments/{serial}/alias",
            async (string serial, UpdateAliasRequest req, UpdateInstrumentAliasUseCase uc, CancellationToken ct) =>
            {
                try
                {
                    await uc.ExecuteAsync(serial, req.Alias, ct);
                    return Results.NoContent();
                }
                catch (PacCollector.Domain.Errors.InstrumentNotFoundException e)
                {
                    return Results.NotFound(new { error = e.Message });
                }
            });

        app.MapPatch("/api/instruments/{serial}/route",
            async (string serial, SetRouteRequest req, SetInstrumentRouteUseCase uc, CancellationToken ct) =>
            {
                var result = await uc.ExecuteAsync(new SetInstrumentRouteInput(
                    Serial: serial,
                    HotFolderFormat: req.HotFolderFormat ?? req.Format,
                    HotFolderDir: req.HotFolderDir ?? req.Dir,
                    Alias: req.Alias,
                    HotFolderTemplate: req.HotFolderTemplate), ct);
                if (!result.Ok) return Results.BadRequest(new { errors = result.Errors });
                // se guardo. Si hay algo para revisar de la carpeta (no existia, queda adentro
                // del contenedor), viaja como aviso; si no, la respuesta va sin cuerpo, como siempre
                return result.Warnings.Count > 0
                    ? Results.Ok(new { warnings = result.Warnings })
                    : Results.NoContent();
            });
    }
}
