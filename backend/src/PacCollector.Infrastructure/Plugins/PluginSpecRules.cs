using System.Text.Json;
using PacCollector.Infrastructure.Plugins.Builtin;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Plugins;

// Las reglas que tiene que cumplir la especificacion de un plugin. Hay UN solo
// lugar: las usan la carga desde disco y la subida por la API. Antes cada una
// tenia las suyas, distintas.
public static class PluginSpecRules
{
    public const int MaxIdLength = 64;

    // El identificador se usa como nombre de archivo. Solo se aceptan letras sin
    // tilde, numeros, guion y guion bajo: asi el nombre de archivo es el mismo
    // identificador y dos plugins distintos no terminan en el mismo archivo
    // (antes "a.b" y "ab" se guardaban los dos como "ab.json").
    public static bool IsSafeId(string? id)
        => !string.IsNullOrEmpty(id)
           && id.Length <= MaxIdLength
           && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_');

    private const string IdRule = "solo puede tener letras sin tilde, números, guion y guion bajo (hasta 64 caracteres)";

    // revisa una especificacion de equipo por red y completa lo que se puede completar
    public static List<string> Check(PacInstrumentSpec spec)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.PluginId)) errors.Add("falta pluginId");
        else if (!IsSafeId(spec.PluginId)) errors.Add($"pluginId '{spec.PluginId}' {IdRule}");
        if (string.IsNullOrWhiteSpace(spec.AnalyzerType)) errors.Add("falta analyzerType");

        spec.FieldSpecs ??= new List<PacFieldSpec>();
        spec.PrimaryKeys ??= new List<string>();
        spec.Message ??= new PacMessageFormat();
        spec.Message.Fields ??= new PacFieldMap();
        if (string.IsNullOrWhiteSpace(spec.DisplayName)) spec.DisplayName = spec.AnalyzerType;

        var layout = spec.Message.Layout;
        if (!string.Equals(layout, "dataDictionary", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(layout, "labelValueList", StringComparison.OrdinalIgnoreCase))
            errors.Add($"message.layout '{layout}' no existe: tiene que ser dataDictionary o labelValueList");

        if (spec.Message.IsLabelValueList)
        {
            if (string.IsNullOrWhiteSpace(spec.Message.SerialField)) errors.Add("falta message.serialField: sin él no se sabe qué equipo mandó la muestra");
            if (string.IsNullOrWhiteSpace(spec.Message.DataList)) errors.Add("falta message.dataList");
        }
        else
        {
            var f = spec.Message.Fields;
            if (string.IsNullOrWhiteSpace(f.Serial)) errors.Add("falta message.fields.serial: sin él no se sabe qué equipo mandó la muestra");
            if (f.DateTimeFormats is null || f.DateTimeFormats.Count == 0 || f.DateTimeFormats.Any(string.IsNullOrWhiteSpace))
                errors.Add("message.fields.dateTimeFormats tiene que traer al menos un formato de fecha y hora");
        }

        var repeated = spec.FieldSpecs
            .Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .GroupBy(x => x.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (repeated.Count > 0) errors.Add($"fieldSpecs repite la clave: {string.Join(", ", repeated)}");
        if (spec.FieldSpecs.Any(x => string.IsNullOrWhiteSpace(x.Key))) errors.Add("fieldSpecs tiene un campo sin key");

        return errors;
    }

    // revisa una especificacion de equipo por impresion
    public static List<string> Check(PrintPluginSpec spec)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.Id)) errors.Add("falta id");
        else if (!IsSafeId(spec.Id)) errors.Add($"id '{spec.Id}' {IdRule}");
        if (string.IsNullOrWhiteSpace(spec.AnalyzerType)) errors.Add("falta analyzerType");
        if (string.IsNullOrWhiteSpace(spec.HeaderMarker)) errors.Add("falta headerMarker");
        if (string.IsNullOrWhiteSpace(spec.DisplayName)) spec.DisplayName = spec.AnalyzerType;

        // Las expresiones regulares se revisan aca. Antes una invalida recien fallaba al
        // armar el plugin (y tiraba abajo el arranque) o devolvia vacio para siempre.
        if (!string.IsNullOrEmpty(spec.HeaderRegexOverride) && SpecRegex.Problem(spec.HeaderRegexOverride) is { } bad)
            errors.Add($"headerRegexOverride no es una expresión válida: {bad}");
        foreach (var mapping in spec.ExtraFieldKeys ?? new())
        {
            if (mapping is null) { errors.Add("extraFieldKeys tiene un elemento vacío"); continue; }
            if (!string.IsNullOrEmpty(mapping.Pattern) && SpecRegex.Problem(mapping.Pattern) is { } why)
                errors.Add($"la expresión del campo {mapping.Key} no es válida: {why}");
        }
        if ((spec.FieldSpecs ?? new()).Any(f => f is null)) errors.Add("fieldSpecs tiene un elemento vacío");
        return errors;
    }

    // Identificadores de los plugins que estan como archivo en una carpeta del
    // usuario. Sirve para decir de donde salio cada plugin (incluido o agregado).
    // "idProperty" es el nombre del campo que lleva el identificador en ese tipo.
    public static IReadOnlyDictionary<string, string> IdsInDirectory(string? dir, string idProperty)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return found;
        foreach (var path in Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path),
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (!string.Equals(prop.Name, idProperty, StringComparison.OrdinalIgnoreCase)) continue;
                    if (prop.Value.ValueKind == JsonValueKind.String && prop.Value.GetString() is { Length: > 0 } id)
                        found[id] = Path.GetFileName(path);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // un archivo que no se puede leer no es un plugin activo
            }
        }
        return found;
    }
}
