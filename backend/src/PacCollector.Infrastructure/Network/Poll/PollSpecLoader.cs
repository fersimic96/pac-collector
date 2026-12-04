using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Network.Poll;

// Carga las fichas de los equipos que se consultan (ver PollSpec) y las revisa.
// Las fichas vienen dentro del programa: son los .json de Network/Poll/Specs.
public static partial class PollSpecLoader
{
    private const string ResourcePrefix = "PacCollector.Infrastructure.Network.Poll.Specs.";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // una etiqueta o un nombre de campo: letras, numeros y guion bajo. Nada que
    // pueda meter otra cosa dentro del pedido que se le manda al equipo.
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex NameRegex();

    public static IReadOnlyList<PollSpec> LoadBuiltin()
    {
        var assembly = typeof(PollSpecLoader).Assembly;
        var specs = new List<PollSpec>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            specs.Add(Parse(reader.ReadToEnd(), name[ResourcePrefix.Length..]));
        }
        return specs;
    }

    // lee una ficha y la revisa. Lanza ConfigInvalidException diciendo que esta mal.
    public static PollSpec Parse(string json, string source)
    {
        PollSpec? spec;
        try
        {
            spec = JsonSerializer.Deserialize<PollSpec>(json, JsonOptions);
        }
        catch (JsonException e)
        {
            throw new ConfigInvalidException("poll_spec", $"{source}: no es un JSON válido: {e.Message}");
        }
        if (spec is null) throw new ConfigInvalidException("poll_spec", $"{source}: la ficha está vacía");

        var errors = Check(spec);
        if (errors.Count > 0)
            throw new ConfigInvalidException("poll_spec", $"{source}: {string.Join("; ", errors)}");
        return spec;
    }

    public static IReadOnlyList<string> Check(PollSpec spec)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.PluginId)) errors.Add("falta pluginId");
        if (string.IsNullOrWhiteSpace(spec.DisplayName)) errors.Add("falta displayName");
        if (string.IsNullOrWhiteSpace(spec.AnalyzerType)) errors.Add("falta analyzerType");

        var poll = spec.Poll ?? new PollMessageSpec();
        if (!IsName(poll.RootTag)) errors.Add($"poll.rootTag tiene que ser una sola palabra, y es \"{poll.RootTag}\"");

        var status = poll.Status ?? new PollStatusSpec();
        if (!IsName(status.Element)) errors.Add("poll.status.element no es un nombre válido");
        if (!IsPath(status.SerialField)) errors.Add("falta poll.status.serialField: sin él no se puede comprobar que contesta el equipo esperado");
        if (!IsPath(status.NewDataField)) errors.Add("falta poll.status.newDataField");
        if (status.NewResultBit is < 0 or > 63) errors.Add("poll.status.newResultBit tiene que estar entre 0 y 63");
        if (status.StatusTextField.Length > 0 && !IsPath(status.StatusTextField)) errors.Add("poll.status.statusTextField no es un nombre válido");
        foreach (var field in status.ResultMarkerFields ?? new List<string>())
            if (!IsPath(field)) errors.Add($"poll.status.resultMarkerFields nombra \"{field}\", que no es un nombre válido");

        var result = poll.Result ?? new PollResultSpec();
        if (!IsName(result.Element)) errors.Add("poll.result.element no es un nombre válido");
        if (!IsPath(result.SerialField)) errors.Add("falta poll.result.serialField");
        if (!IsPath(result.SampleIdField)) errors.Add("falta poll.result.sampleIdField");
        foreach (var (name, field) in new[] { ("operatorField", result.OperatorField), ("programField", result.ProgramField),
                                              ("startTimeField", result.StartTimeField), ("endTimeField", result.EndTimeField) })
            if (field.Length > 0 && !IsPath(field)) errors.Add($"poll.result.{name} no es un nombre válido");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in result.Values ?? new List<PollValueSpec>())
        {
            if (string.IsNullOrWhiteSpace(value.Key)) { errors.Add("hay un valor sin key"); continue; }
            if (!keys.Add(value.Key)) errors.Add($"el valor {value.Key} está repetido");
            if (!IsPath(value.Field)) errors.Add($"el valor {value.Key} no dice de qué campo sale");
            if (value.DivideBy is <= 0) errors.Add($"el valor {value.Key} tiene divideBy menor o igual a cero");
            if (value.Decimals is < 0 or > 10) errors.Add($"el valor {value.Key} pide decimales fuera de 0 a 10");
            if (value.Decimals is not null && value.DivideBy is null) errors.Add($"el valor {value.Key} pide decimales pero no es un número (falta divideBy)");
        }
        foreach (var key in spec.PrimaryKeys ?? new List<string>())
            if (!keys.Contains(key)) errors.Add($"primaryKeys nombra {key}, que no está entre los valores");
        return errors;
    }

    private static bool IsName(string? text) => !string.IsNullOrEmpty(text) && NameRegex().IsMatch(text);

    // un campo, o una seccion y un campo separados por "/"
    private static bool IsPath(string? text) => !string.IsNullOrEmpty(text) && text.Split('/').All(IsName);
}
