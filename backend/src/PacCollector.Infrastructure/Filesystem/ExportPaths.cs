using System.Globalization;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Filesystem;

// decide EN QUE CARPETA y CON QUE NOMBRE se escribe cada archivo de una muestra.
// No escribe nada: solo arma rutas.
internal sealed class ExportPaths
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly string _dbDir;
    private readonly string _recentDir;

    public ExportPaths(string dbDir, string recentDir)
    {
        _dbDir = dbDir;
        _recentDir = recentDir;
    }

    public string GlobalDir => Path.Combine(_dbDir, "_global");
    public string UnknownDir => Path.Combine(_dbDir, "_unknown");

    public string DbRoot(Sample sample, AppConfig cfg)
    {
        if (cfg.Instruments.TryGetValue(sample.AnalyzerType, out var inst)
            && !string.IsNullOrEmpty(inst.OutputDir))
            return inst.OutputDir;
        return Path.Combine(_dbDir, InstrumentFolderName(sample));
    }

    public string RecentRoot(Sample sample, AppConfig cfg)
    {
        if (cfg.Instruments.TryGetValue(sample.AnalyzerType, out var inst)
            && !string.IsNullOrEmpty(inst.RecentDir))
            return inst.RecentDir;
        return Path.Combine(_recentDir, InstrumentFolderName(sample));
    }

    // nombre del archivo que junta una fila por muestra. Con rotacion anual, el año es el de
    // la hora local en que se recibio la muestra.
    public static string MasterCsvName(string? rotation, DateTimeOffset receivedAt)
        => string.Equals(rotation, "yearly", StringComparison.OrdinalIgnoreCase)
            ? $"master-{receivedAt.ToLocalTime().Year.ToString(Inv)}.csv"
            : "master.csv";

    public static string InstrumentFolderName(Sample sample)
        => $"{SafeFilename.Sanitize(sample.Serial.AsString)}_{SafeFilename.Sanitize(sample.AnalyzerType)}";

    public static string BaseFilename(Sample sample, GeneralSettings cfg)
    {
        var parts = new List<string>();
        if (cfg.ShowAnalyzerSn)
            parts.Add(SafeFilename.Sanitize(sample.Serial.AsString).AsString);
        if (cfg.ShowSampleId)
            parts.Add(SafeFilename.Sanitize(sample.SampleIdentifier).AsString);
        if (cfg.ShowStartTime)
        {
            var t = sample.StartAt ?? sample.ReceivedAt;
            parts.Add(t.ToString("yyyyMMdd_HHmm", Inv));
        }
        if (parts.Count == 0)
        {
            parts.Add(sample.ReceivedAt.ToString("yyyyMMdd_HHmmss", Inv));
            parts.Add(sample.Uuid.Length > 8 ? sample.Uuid[..8] : sample.Uuid);
        }
        return string.Join("_", parts);
    }

    // deja en la carpeta solo los "keep" archivos mas nuevos y devuelve cuantos borro. Es mantenimiento: si
    // falla no se interrumpe el guardado de la muestra.
    public static int KeepNewest(string dir, int keep)
    {
        if (keep < 1) return 0;
        var deleted = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            var old = new DirectoryInfo(dir).GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal)
                .Skip(keep);
            foreach (var file in old) { file.Delete(); deleted++; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se reintenta con la proxima muestra */ }
        return deleted;
    }

    // Devuelve un nombre base que no pise el archivo de OTRA muestra.
    //
    // El nombre base sale de serie + identificador + minuto de inicio, asi que dos
    // muestras distintas pueden coincidir. Si ya hay un archivo con ese nombre y su
    // contenido es otro, se agrega un tramo del identificador unico de la muestra.
    // Si el contenido es el mismo (se esta reintentando la misma muestra) se
    // reutiliza el nombre, para no dejar copias.
    public static string UniqueBaseName(string existingFilePath, string baseName, Sample sample, string contentOfThisSample)
    {
        if (!File.Exists(existingFilePath)) return baseName;
        try
        {
            if (File.ReadAllText(existingFilePath) == contentOfThisSample) return baseName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // no se pudo leer: se trata como si fuera de otra muestra
        }
        var suffix = SafeFilename.Sanitize(sample.Uuid.Length > 8 ? sample.Uuid[..8] : sample.Uuid).AsString;
        return $"{baseName}_{suffix}";
    }
}
