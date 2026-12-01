using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;

namespace PacCollector.Api.Endpoints;

public sealed record SetPluginEnabledRequest(bool Enabled);

public static class PluginEndpoints
{
    public static void MapPluginEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/plugins", (ListPluginsUseCase uc) => Results.Ok(uc.Execute()));

        // como mostrar las muestras de cada tipo de equipo (resultado principal, etiquetas, unidades)
        app.MapGet("/api/instrument-types", (ListInstrumentTypesUseCase uc) => Results.Ok(uc.Execute()));

        app.MapPatch("/api/plugins/{id}/enabled",
            (string id, SetPluginEnabledRequest req, SetPluginEnabledUseCase uc) =>
                uc.Execute(id, req.Enabled)
                    ? Results.NoContent()
                    : Results.NotFound(new { error = "plugin not found", id }));

        // el cuerpo del POST es la especificacion del plugin, en JSON
        app.MapPost("/api/plugins/lims", (HttpRequest req, UploadPluginUseCase uc) => Upload(PluginKind.Lims, req, uc));
        app.MapPost("/api/plugins/print", (HttpRequest req, UploadPluginUseCase uc) => Upload(PluginKind.Print, req, uc));

        // solo se pueden borrar los plugins agregados por el usuario
        app.MapDelete("/api/plugins/lims/{id}", (string id, DeletePluginUseCase uc) => ToHttp(uc.Execute(PluginKind.Lims, id)));
        app.MapDelete("/api/plugins/print/{id}", (string id, DeletePluginUseCase uc) => ToHttp(uc.Execute(PluginKind.Print, id)));

        app.MapPost("/api/plugins/reload", (ReloadPluginsUseCase uc) => ToHttp(uc.Execute()));
    }

    private static async Task<IResult> Upload(PluginKind kind, HttpRequest req, UploadPluginUseCase uc)
    {
        using var reader = new StreamReader(req.Body);
        var raw = await reader.ReadToEndAsync();
        var result = uc.Execute(kind, raw);
        return result.Ok ? Results.Created("/api/plugins", result) : ToHttp(result);
    }

    // traduce como termino la operacion al codigo HTTP que corresponde
    private static IResult ToHttp(PluginChangeResult result) => result.Outcome switch
    {
        PluginChangeOutcome.Ok => Results.Ok(result),
        PluginChangeOutcome.Invalid => Results.BadRequest(result),
        PluginChangeOutcome.NotFound => Results.NotFound(result),
        _ => Results.Json(result, statusCode: StatusCodes.Status500InternalServerError),
    };
}
