using System.Globalization;
using System.Text;
using System.Text.Json;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Domain.Config;
using PacCollector.Infrastructure.Config;
using PacCollector.Infrastructure.Hotfolder;

namespace PacCollector.Infrastructure.Filesystem;

// Escribe en el disco los archivos de una muestra. Esta clase solo ORDENA los
// pasos; cada parte del trabajo esta en una pieza propia:
//   ExportPaths          en que carpeta y con que nombre
//   SampleFormatters     el texto de cada formato
//   HotFolderExporter    el archivo para la carpeta del LIMS (WriteToFolderAsync)
//   UnknownPayloadWriter la copia de los mensajes no reconocidos
//   AtomicWriter         la escritura segura ante cortes
public sealed class FileWriterImpl : IFileWriter
{
    private const string MasterHeader = "timestamp,serial,analyzerType,sampleId,operator,program,startAt,endAt,ibp,fbp,residue,recovery,fbpVolume\n";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly IConfigStore _config;
    private readonly IInstrumentRepository? _instruments;   // el catalogo: de ahi sale el alias del equipo
    private readonly ExportPaths _paths;                 // en que carpeta y con que nombre
    private readonly HotFolderExporter _hotFolder;       // el archivo para el LIMS
    private readonly UnknownPayloadWriter _unknown;      // copia de los mensajes no reconocidos
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public FileWriterImpl(
        string dbDir,
        string recentDir,
        IConfigStore config,
        IReadOnlyDictionary<string, HotfolderTemplate>? hotfolderTemplates = null,
        IInstrumentRepository? instruments = null)
    {
        _config = config;
        _instruments = instruments;
        _paths = new ExportPaths(dbDir, recentDir);
        _hotFolder = new HotFolderExporter(
            hotfolderTemplates ?? new Dictionary<string, HotfolderTemplate>(StringComparer.Ordinal));
        _unknown = new UnknownPayloadWriter(_paths.UnknownDir, () => (int)_config.Snapshot().General.UnknownKeep);
    }

    public Task<UnknownPayloadSaved> WriteUnknownPayloadAsync(
        ReadOnlyMemory<byte> raw,
        string? analyzerType,
        string? sourceIp,
        string reason,
        DateTimeOffset receivedAt,
        CancellationToken ct = default)
        => _unknown.WriteAsync(raw, analyzerType, sourceIp, reason, receivedAt, ct);

    // El archivo de la carpeta destino del equipo. Lleva el mismo nombre que le toca a la
    // muestra en los archivos propios del programa, se escriba en el momento o despues
    // (cuando el equipo recien entonces tiene carpeta).
    public async Task<FolderWriteResult> WriteToFolderAsync(Sample sample, CancellationToken ct = default)
    {
        var cfg = _config.Snapshot();
        var rawFormat = string.Equals(sample.RawFormat, "xml", StringComparison.OrdinalIgnoreCase) ? "xml" : "json";
        var plainName = ExportPaths.BaseFilename(sample, cfg.General);
        var baseName = ExportPaths.UniqueBaseName(
            Path.Combine(_paths.DbRoot(sample, cfg), rawFormat, $"{plainName}.{rawFormat}"), plainName, sample, sample.RawJson);

        var catalogAlias = _instruments is null
            ? null
            : (await _instruments.FindBySerialAsync(sample.Serial.AsString, ct))?.Alias;
        return await _hotFolder.WriteAsync(sample, cfg, baseName, sample.IsDistillation, catalogAlias, ct);
    }

    // Los archivos propios del programa. El de la carpeta destino va aparte (WriteToFolderAsync).
    public async Task WriteSampleArtifactsAsync(Sample sample, CancellationToken ct = default)
    {
        var cfg = _config.Snapshot();
        var formats = cfg.OutputFormats;
        var general = cfg.General;

        cfg.Instruments.TryGetValue(sample.AnalyzerType, out var instSettings);
        var showKey = instSettings?.ShowKey ?? general.ShowKey;
        var showUnit = instSettings?.ShowUnit ?? general.ShowUnit;
        var delimiter = general.Delimiter == "TAB" ? "\t" : general.Delimiter;
        var eolStr = EolTranslator.Translate(general.Eol);

        // el mensaje original se guarda con su formato: "json", o "xml" para el OptiDist
        var rawFormat = string.Equals(sample.RawFormat, "xml", StringComparison.OrdinalIgnoreCase) ? "xml" : "json";
        var dbRoot = _paths.DbRoot(sample, cfg);
        var recentRoot = _paths.RecentRoot(sample, cfg);
        // el nombre no pisa el archivo de otra muestra que coincida en serie, identificador y minuto
        var plainName = ExportPaths.BaseFilename(sample, general);
        var baseName = ExportPaths.UniqueBaseName(
            Path.Combine(dbRoot, rawFormat, $"{plainName}.{rawFormat}"), plainName, sample, sample.RawJson);

        await EnsureDirsAsync(dbRoot, formats, rawFormat, ct);
        if (formats.MirrorToRecent)
            await EnsureDirsAsync(recentRoot, formats, rawFormat, ct);

        var dbGlobal = _paths.GlobalDir;
        if (formats.WriteGlobalMasterCsv)
            Directory.CreateDirectory(dbGlobal);

        // el txt lims aplica solo a destilacion
        // lo dice el plugin que interpreto la muestra (su especificacion), no un nombre de equipo escrito aca
        var isDistillation = sample.IsDistillation;

        var jsonPath = Path.Combine(dbRoot, rawFormat, $"{baseName}.{rawFormat}");
        if (formats.WriteJson)
            await AtomicWriter.WriteAllTextAsync(jsonPath, sample.RawJson, ct);

        var txtPath = Path.Combine(dbRoot, "samples", $"{baseName}.txt");
        if (formats.WriteLimsTxt && isDistillation)
        {
            var body = SampleFormatters.LimsClassicText(sample, delimiter, eolStr, showKey, showUnit);
            await AtomicWriter.WriteAllTextAsync(txtPath, body, ct);
        }

        var reportPath = Path.Combine(dbRoot, "reports", $"{baseName}.legible.txt");
        string? reportBody = null;
        if (formats.WriteLegibleTxt)
        {
            reportBody = SampleFormatters.LegibleReport(sample);
            await AtomicWriter.WriteAllTextAsync(reportPath, reportBody, ct);
        }

        var curvePath = Path.Combine(dbRoot, "curves", $"{baseName}.curva.csv");
        if (formats.WriteCurveCsv && !sample.Curve.IsEmpty)
            await AtomicWriter.WriteAllTextAsync(curvePath, SampleFormatters.CurveCsv(sample), ct);

        if (formats.MirrorToRecent)
        {
            if (formats.WriteJson)
                TryCopy(jsonPath, Path.Combine(recentRoot, rawFormat, $"{baseName}.{rawFormat}"));
            if (formats.WriteLimsTxt && isDistillation)
                TryCopy(txtPath, Path.Combine(recentRoot, "samples", $"{baseName}.txt"));
            if (formats.WriteLegibleTxt)
                TryCopy(reportPath, Path.Combine(recentRoot, "reports", $"{baseName}.legible.txt"));
            if (formats.WriteCurveCsv && !sample.Curve.IsEmpty)
                TryCopy(curvePath, Path.Combine(recentRoot, "curves", $"{baseName}.curva.csv"));

            // la carpeta de recientes guarda solo los ultimos archivos de cada tipo
            foreach (var sub in new[] { rawFormat, "samples", "reports", "curves" })
                ExportPaths.KeepNewest(Path.Combine(recentRoot, sub), (int)general.RecentKeep);
        }

        if (formats.WriteLegibleTxt && reportBody is not null)
            try { await AtomicWriter.WriteAllTextAsync(Path.Combine(dbRoot, "latest.txt"), reportBody, ct); }
            catch (Exception e) when (e is not OutOfMemoryException) { /* best-effort */ }

        await _writeLock.WaitAsync(ct);
        try
        {
            var row = SampleFormatters.MasterRow(sample);
            var masterName = ExportPaths.MasterCsvName(general.MasterCsvRotation, sample.ReceivedAt);
            if (formats.WriteMasterCsv)
                await AppendMasterCsvAsync(Path.Combine(dbRoot, masterName), row, ct);
            if (formats.WriteGlobalMasterCsv)
                await AppendMasterCsvAsync(Path.Combine(dbGlobal, masterName), row, ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static async Task EnsureDirsAsync(string folderRoot, OutputFormats formats, string rawFormat, CancellationToken ct)
    {
        var subs = new List<string>();
        if (formats.WriteJson) subs.Add(rawFormat);
        if (formats.WriteLimsTxt) subs.Add("samples");
        if (formats.WriteLegibleTxt) subs.Add("reports");
        if (formats.WriteCurveCsv) subs.Add("curves");
        foreach (var sub in subs)
        {
            var p = Path.Combine(folderRoot, sub);
            try { Directory.CreateDirectory(p); }
            catch (Exception e)
            {
                throw new ConfigInvalidException("db_dir", $"cannot create {p}: {e.Message}");
            }
        }
        await Task.CompletedTask;
    }

    private static void TryCopy(string src, string dst)
    {
        try { File.Copy(src, dst, overwrite: true); }
        catch { /* best-effort mirror */ }
    }

    // ── formatos ──

    // master.csv append-only con header en la primera escritura, write-through + fsync para durability
    private static async Task AppendMasterCsvAsync(string path, string row, CancellationToken ct)
    {
        var needsHeader = !File.Exists(path);
        await using var fs = new FileStream(
            path, FileMode.Append, FileAccess.Write, FileShare.Read,
            4096, FileOptions.WriteThrough | FileOptions.Asynchronous);
        if (needsHeader)
        {
            var header = Encoding.UTF8.GetBytes(MasterHeader);
            await fs.WriteAsync(header, ct);
        }
        var bytes = Encoding.UTF8.GetBytes(row);
        await fs.WriteAsync(bytes, ct);
        await fs.FlushAsync(ct);
        fs.Flush(flushToDisk: true);
    }
}
