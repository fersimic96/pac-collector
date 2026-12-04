using System.Text.Json;
using System.Text.Json.Serialization;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Plugins.Builtin;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Plugins;

// revisa el texto de una especificacion de plugin: que sea JSON valido, que tenga
// los campos obligatorios de su tipo, y lo devuelve normalizado (camelCase, indentado)
public sealed class PluginSpecValidator : IPluginSpecValidator
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static readonly JsonSerializerOptions PersistOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public PluginSpecValidation Validate(PluginKind kind, string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return PluginSpecValidation.Fail("body vacio");

        return kind == PluginKind.Lims ? ValidateLims(rawJson) : ValidatePrint(rawJson);
    }

    private static PluginSpecValidation ValidateLims(string rawJson)
    {
        PacInstrumentSpec? spec;
        try { spec = JsonSerializer.Deserialize<PacInstrumentSpec>(rawJson, ReadOptions); }
        catch (JsonException e) { return PluginSpecValidation.Fail($"JSON invalido: {e.Message}"); }

        if (spec is null) return PluginSpecValidation.Fail("spec deserializado como null");

        // las mismas reglas que al cargar los plugins desde el disco
        var errs = PluginSpecRules.Check(spec);
        if (errs.Count > 0) return PluginSpecValidation.Fail(errs.ToArray());

        return PluginSpecValidation.Pass(spec.PluginId, JsonSerializer.Serialize(spec, PersistOptions));
    }

    private static PluginSpecValidation ValidatePrint(string rawJson)
    {
        PrintPluginSpec? spec;
        try { spec = JsonSerializer.Deserialize<PrintPluginSpec>(rawJson, ReadOptions); }
        catch (JsonException e) { return PluginSpecValidation.Fail($"JSON invalido: {e.Message}"); }

        if (spec is null) return PluginSpecValidation.Fail("spec deserializado como null");

        var errs = PluginSpecRules.Check(spec);
        if (errs.Count > 0) return PluginSpecValidation.Fail(errs.ToArray());

        return PluginSpecValidation.Pass(spec.Id, JsonSerializer.Serialize(spec, PersistOptions));
    }
}
