namespace PacCollector.Domain.Ports;

// resultado de revisar el texto de una especificacion de plugin. Si Ok es true,
// PluginId es el identificador que declara y NormalizedJson el texto listo para
// guardar. Si es false, Errors dice que falta o que esta mal.
public sealed record PluginSpecValidation(
    bool Ok,
    IReadOnlyList<string> Errors,
    string PluginId,
    string NormalizedJson)
{
    public static PluginSpecValidation Pass(string pluginId, string normalizedJson)
        => new(true, Array.Empty<string>(), pluginId, normalizedJson);

    public static PluginSpecValidation Fail(params string[] errors)
        => new(false, errors, "", "");
}

// contrato para revisar una especificacion de plugin antes de guardarla.
// No toca el disco ni cambia los plugins activos.
public interface IPluginSpecValidator
{
    PluginSpecValidation Validate(PluginKind kind, string rawJson);
}
