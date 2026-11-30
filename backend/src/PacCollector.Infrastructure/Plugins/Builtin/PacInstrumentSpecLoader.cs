using System.Reflection;
using System.Text.Json;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Plugins.Builtin;

// carga PacInstrumentSpec desde JSON. Dos fuentes en orden:
//   1) override en disco: <pluginsDir>/lims/*.json
//   2) embedded resources: PacCollector.Infrastructure.Plugins.Builtin.Specs.*.json
// override en disco permite agregar/cambiar equipos sin recompilar.
public static class PacInstrumentSpecLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlyList<PacInstrumentSpec> LoadAll(string? overrideDir = null)
        => SpecFileLoader.LoadAll(
            typeof(PacInstrumentSpecLoader).Assembly,
            "PacCollector.Infrastructure.Plugins.Builtin.Specs.",
            overrideDir, Parse, spec => spec.PluginId, "plugins-red");

    private static PacInstrumentSpec? Parse(string json, string source)
    {
        try
        {
            var spec = JsonSerializer.Deserialize<PacInstrumentSpec>(json, JsonOptions);
            if (spec is null) return null;
            ValidateOrThrow(spec, source);
            return spec;
        }
        catch (JsonException e)
        {
            throw new ConfigInvalidException("lims_plugin_spec", $"failed to parse {source}: {e.Message}");
        }
    }

    private static void ValidateOrThrow(PacInstrumentSpec spec, string source)
    {
        // las mismas reglas que al subir un plugin por la API
        var errors = PluginSpecRules.Check(spec);
        if (errors.Count > 0)
            throw new ConfigInvalidException("lims_plugin_spec", $"{source}: {string.Join("; ", errors)}");
    }
}
