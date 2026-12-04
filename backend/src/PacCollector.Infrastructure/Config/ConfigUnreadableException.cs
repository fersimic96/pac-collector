namespace PacCollector.Infrastructure.Config;

// El archivo de configuracion existe pero no se pudo LEER (otro programa lo tiene
// abierto, o no hay permiso). No es lo mismo que un archivo dañado: el contenido
// puede estar perfecto. Por eso el programa no arranca con valores de fabrica:
// se detiene, para no trabajar sin las rutas de exportacion ni pisar despues el
// archivo bueno.
public sealed class ConfigUnreadableException : Exception
{
    public ConfigUnreadableException(string path, Exception inner)
        : base($"no se pudo leer la configuración ({path}): {inner.Message}", inner)
    {
    }
}
