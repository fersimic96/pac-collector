using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Hotfolder;

namespace PacCollector.Infrastructure.Filesystem;

// escribe el archivo que va a la carpeta de donde lo levanta el LIMS, segun la
// ruta configurada para el equipo (por numero de serie) o para su tipo
internal sealed class HotFolderExporter
{
    private readonly IReadOnlyDictionary<string, HotfolderTemplate> _templates;

    public HotFolderExporter(IReadOnlyDictionary<string, HotfolderTemplate> templates) => _templates = templates;

    public async Task<FolderWriteResult> WriteAsync(
        Sample sample,
        AppConfig cfg,
        string baseName,
        bool isDistillation,
        string? catalogAlias,
        CancellationToken ct)
    {
        HotFolderFormat? fmt = null;
        string? dir = null;
        string? routeAlias = null;
        string? templateName = null;
        if (cfg.InstrumentRoutes.TryGetValue(sample.Serial.AsString, out var route))
        {
            fmt = route.HotFolderFormat;
            dir = route.HotFolderDir;
            routeAlias = string.IsNullOrWhiteSpace(route.Alias) ? null : route.Alias;
            templateName = route.HotFolderTemplate;
        }
        else if (cfg.Instruments.TryGetValue(sample.AnalyzerType, out var inst))
        {
            fmt = inst.HotFolderFormat;
            dir = inst.HotFolderDir;
            routeAlias = string.IsNullOrWhiteSpace(inst.Alias) ? null : inst.Alias;
            templateName = inst.HotFolderTemplate;
        }
        // el alias del equipo es el del catalogo. Los de la ruta y del tipo quedan solo
        // como respaldo para configuraciones anteriores.
        if (!string.IsNullOrWhiteSpace(catalogAlias)) routeAlias = catalogAlias;

        // sin carpeta, o con la salida desactivada (ni formato ni plantilla): el equipo todavia
        // no tiene a donde mandar. No se escribe nada y se avisa, para que la muestra espere.
        if (string.IsNullOrEmpty(dir)) return FolderWriteResult.NoFolder;
        if (fmt is null && string.IsNullOrEmpty(templateName)) return FolderWriteResult.NoFolder;

        try { Directory.CreateDirectory(dir); }
        catch (Exception e) { throw new ConfigInvalidException("hot_folder_dir", $"cannot create {dir}: {e.Message}"); }

        // template-driven path (nuevo). Si la route/settings tiene HotFolderTemplate
        // seteado y el template existe, se usa. Si esta seteado pero no existe, log
        // y cae al enum fallback (no rompe el flow).
        (string filename, string body)? payload = null;
        // la plantilla que arma el archivo, si es una plantilla: ella dice el nombre, la
        // codificacion y si el nombre conserva los espacios
        HotfolderTemplate? usedTemplate = null;
        if (!string.IsNullOrEmpty(templateName))
        {
            if (_templates.TryGetValue(templateName, out var template))
            {
                var rendered = HotfolderTemplateRenderer.Render(template, sample, routeAlias);
                payload = (rendered.Filename, rendered.Body);
                usedTemplate = template;
            }
            else
            {
                LoadWarnings.Report($"[plantillas] no existe la plantilla '{templateName}': se usa el formato elegido para el equipo");
            }
        }

        // El formato "LIMS" de un equipo cuyo tipo tiene plantilla propia (hoy el OptiDist:
        // el archivo igual al que escribia IRIS). La plantilla pone el contenido y tambien
        // el nombre: para el OptiDist, el nombre de la muestra ("1009602.txt"), como IRIS.
        if (payload is null && fmt == HotFolderFormat.LimsEthernet && isDistillation
            && LimsTemplateFor(sample, routeAlias) is { } limsTemplate)
        {
            var rendered = HotfolderTemplateRenderer.Render(limsTemplate, sample, routeAlias);
            payload = (rendered.Filename, rendered.Body);
            usedTemplate = limsTemplate;
        }

        // enum fallback (legacy path): si no hay template o no se encontro, usar el switch
        if (payload is null && fmt is not null)
        {
            payload = fmt switch
            {
                HotFolderFormat.LimsEthernet when isDistillation
                    => ($"{baseName}.txt", SampleFormatters.LimsEthernetTxt(sample, routeAlias)),
                HotFolderFormat.LimsEthernet => null,
                HotFolderFormat.CsvAll => ($"{baseName}.csv", SampleFormatters.SampleAllCsv(sample, routeAlias)),
                HotFolderFormat.Csv => ($"{baseName}.curva.csv", SampleFormatters.CurveCsv(sample)),
                _ => null,
            };
        }
        // el equipo tiene salida, pero esta muestra no lleva archivo en ese formato (por
        // ejemplo, el texto clasico de LIMS es solo para ensayos de destilacion)
        if (payload is null) return FolderWriteResult.NotApplicable;

        try
        {
            // los formatos clasicos (sin plantilla) se escriben en UTF-8, como siempre
            var bytes = TemplateEncoding.GetBytes(usedTemplate?.Encoding, payload.Value.body);
            var target = SafeTarget(dir, payload.Value.filename, bytes, usedTemplate?.KeepSpacesInFilename ?? false);
            await AtomicWriter.WriteAllBytesAsync(target, bytes, ct);
            return FolderWriteResult.Written;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new ConfigInvalidException("hot_folder_dir", $"write hot folder: {e.Message}");
        }
    }

    // La plantilla que hace de archivo de LIMS para el tipo de equipo de la muestra, si hay
    // alguna que lo declare ("limsDefaultFor") y que sirva para esta muestra ("onlyIf").
    // Si hay mas de una, gana la primera por nombre, para que el resultado no dependa del
    // orden en que se cargaron.
    private HotfolderTemplate? LimsTemplateFor(Sample sample, string? alias)
        => _templates.Values
            .Where(t => t.LimsDefaultFor.Any(type => string.Equals(type, sample.AnalyzerType, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .FirstOrDefault(t => HotfolderTemplateRenderer.Applies(t, sample, alias));

    // arma la ruta final dentro de la carpeta de exportacion.
    //
    // El nombre puede venir de una plantilla cargada por el usuario: se le quitan
    // las carpetas y los caracteres prohibidos, y se comprueba que el resultado
    // quede DENTRO de la carpeta. Asi una plantilla no puede escribir en otro lado.
    // Si ya existe un archivo con ese nombre y otro contenido, no se pisa: se
    // agrega un numero ("1035933.txt", "1035933_2.txt"). Pasa cuando se repite el
    // ensayo de una misma muestra y el primer archivo sigue en la carpeta.
    internal static string SafeTarget(string dir, string filename, string body)
        => SafeTarget(dir, filename, TemplateEncoding.GetBytes("utf-8", body), keepSpaces: false);

    // "content" son los bytes que se van a escribir: se compara con ellos, no con el
    // texto, para que de lo mismo en cualquier codificacion.
    internal static string SafeTarget(string dir, string filename, byte[] content, bool keepSpaces)
    {
        // Una plantilla cuyo nombre queda vacio, "." o ".." esta mal armada: se rechaza con
        // el motivo en lugar de escribir un archivo con un nombre inventado. Se mira antes de
        // limpiar, porque la limpieza convierte esos nombres en "_".
        var asked = Path.GetFileName(filename.Replace('\\', '/')).Trim();
        var name = SafeFilename.Sanitize(asked, keepSpaces).AsString;
        // tampoco sirve un nombre que es solo la extension (".txt"): pasa cuando la plantilla
        // arma el nombre con un dato que la muestra no trae
        if (name.Length == 0 || asked.Trim('.').Length == 0 || Path.GetFileNameWithoutExtension(name).Length == 0)
            throw new ConfigInvalidException("hot_folder_template", $"nombre de archivo invalido: '{filename}'");

        var root = Path.GetFullPath(dir);
        var target = Path.GetFullPath(Path.Combine(root, name));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(rootWithSeparator, StringComparison.Ordinal))
            throw new ConfigInvalidException("hot_folder_template", $"el archivo '{filename}' quedaria fuera de la carpeta de exportacion");

        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var n = 2; File.Exists(target); n++)
        {
            try
            {
                if (File.ReadAllBytes(target).AsSpan().SequenceEqual(content)) return target;   // la misma muestra, reintentada
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se trata como distinto */ }
            target = Path.Combine(root, $"{stem}_{n}{ext}");
        }
        return target;
    }
}
