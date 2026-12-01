using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;

namespace PacCollector.Api.Endpoints;

public static class ConfigEndpoints
{
    public static void MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/config", (GetConfigUseCase uc) => Results.Ok(uc.Execute()));

        app.MapPost("/api/config", (AppConfig? cfg, UpdateConfigUseCase uc) =>
        {
            var result = uc.Execute(cfg);
            return result.Ok
                ? Results.NoContent()
                : Results.BadRequest(new { errors = result.Errors });
        });
    }
}
