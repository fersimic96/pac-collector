using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Endpoints;

public static class ConfigEndpoints
{
    public static void MapConfigEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/config", (GetConfigUseCase uc) => Results.Ok(uc.Execute()));

        app.MapPost("/api/config", (AppConfigDto? cfg, UpdateConfigUseCase uc) =>
        {
            var result = uc.ExecuteFromScreen(cfg);
            return result.Ok
                ? Results.NoContent()
                : Results.BadRequest(new { errors = result.Errors });
        });
    }
}
