using System.Reflection;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Plugins;

// Carga especificaciones de plugins desde archivos .json. Es UN solo codigo para
// los dos tipos de plugin (red e impresion): antes cada uno tenia su copia, casi
// igual linea por linea.
//
// Dos origenes, en este orden:
//   1) las incluidas dentro del programa (recursos embebidos)
//   2) las de la carpeta del usuario, que reemplazan a una incluida con el mismo identificador
//
// Una incluida mal escrita es un error del programa y hace fallar el arranque.
// Una del usuario mal escrita se saltea con un aviso: no puede impedir arrancar.
public static class SpecFileLoader
{
    // resourcePrefix: prefijo del nombre de los recursos embebidos de ese tipo
    // parse: convierte el texto en una especificacion, o lanza ConfigInvalidException
    // idOf: el identificador de una especificacion
    // tag: nombre corto para los avisos
    public static IReadOnlyList<T> LoadAll<T>(
        Assembly assembly,
        string resourcePrefix,
        string? overrideDir,
        Func<string, string, T?> parse,
        Func<T, string> idOf,
        string tag) where T : class
    {
        var specs = new Dictionary<string, T>(StringComparer.Ordinal);

        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(resourcePrefix, StringComparison.Ordinal)) continue;
            if (!name.EndsWith(".json", StringComparison.Ordinal)) continue;
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            if (parse(reader.ReadToEnd(), name) is { } spec) specs[idOf(spec)] = spec;
        }

        if (!string.IsNullOrEmpty(overrideDir) && Directory.Exists(overrideDir))
        {
            foreach (var path in Directory.GetFiles(overrideDir, "*.json", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (parse(File.ReadAllText(path), path) is { } spec) specs[idOf(spec)] = spec;
                }
                // Cualquier falla de un archivo agregado por el usuario lo saltea, sea del tipo
                // que sea (un campo en null daba otro tipo de error, que llegaba hasta el
                // arranque y dejaba sin funcionar a todos los equipos).
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    LoadWarnings.Report($"[{tag}] se saltea {path}: {e.Message}");
                }
            }
        }

        return specs.Values.ToList();
    }
}
