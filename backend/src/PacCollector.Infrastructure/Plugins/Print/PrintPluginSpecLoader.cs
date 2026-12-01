using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Plugins.Print;

// carga PrintPluginSpec desde JSON. Tres fuentes en orden:
//   1) override en disco: <pluginsDir>/print/*.json
//   2) embedded resources del assembly: PacCollector.Infrastructure.Plugins.Print.Specs.*.json
// dejar override en disco permite agregar/cambiar equipos sin recompilar.
public static class PrintPluginSpecLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static IReadOnlyList<PrintPluginSpec> LoadAll(string? overrideDir = null)
        => SpecFileLoader.LoadAll(
            typeof(PrintPluginSpecLoader).Assembly,
            "PacCollector.Infrastructure.Plugins.Print.Specs.",
            overrideDir, Parse, spec => spec.Id, "plugins-impresion");

    // carga UN spec desde un path explicito. Util para herramientas CLI que
    // validan un spec aislado contra un fixture sin pasar por LoadAll.
    // Strict: cualquier error parsea/valida tira ConfigInvalidException.
    public static PrintPluginSpec LoadFromFile(string path)
    {
        var raw = File.ReadAllText(path);
        var spec = Parse(raw, source: path);
        if (spec is null)
            throw new ConfigInvalidException("print_plugin_spec", $"{path}: empty or null spec");
        return spec;
    }

    private static PrintPluginSpec? Parse(string json, string source)
    {
        try
        {
            var spec = JsonSerializer.Deserialize<PrintPluginSpec>(json, JsonOptions);
            if (spec is null) return null;
            ValidateOrThrow(spec, source);
            return spec;
        }
        catch (JsonException e)
        {
            throw new ConfigInvalidException("print_plugin_spec", $"failed to parse {source}: {e.Message}");
        }
    }

    private static void ValidateOrThrow(PrintPluginSpec spec, string source)
    {
        // las mismas reglas que al subir un plugin por la API
        var errors = PluginSpecRules.Check(spec);
        if (errors.Count > 0)
            throw new ConfigInvalidException("print_plugin_spec", $"{source}: {string.Join("; ", errors)}");
    }
}
