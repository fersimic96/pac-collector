namespace PacCollector.Application.Dtos;

// como termino un cambio sobre los plugins
public enum PluginChangeOutcome
{
    Ok,        // se hizo
    Invalid,   // lo que se pidio esta mal (especificacion invalida)
    NotFound,  // el plugin pedido no existe entre los agregados por el usuario
    Failed,    // lo pedido era correcto pero fallo al guardar, borrar o recargar
}

// resultado de subir, borrar o recargar plugins. No incluye rutas del disco.
public sealed record PluginChangeResult(
    PluginChangeOutcome Outcome,
    IReadOnlyList<string> Errors,
    string? PluginId,
    bool ReplacedPrevious,
    int ActivePluginsCount)
{
    public bool Ok => Outcome == PluginChangeOutcome.Ok;
}
