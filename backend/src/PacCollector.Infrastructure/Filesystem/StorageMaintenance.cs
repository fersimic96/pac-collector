using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Filesystem;

// Limpieza de las carpetas donde el programa escribe. Corre al arrancar y cada
// tanto. Antes no habia ninguna: los temporales de una escritura cortada
// quedaban para siempre, y las carpetas crecian sin limite.
//
// Nunca toca master.csv ni la base de datos.
public sealed class StorageMaintenance
{
    // un temporal mas viejo que esto es de una escritura que no termino
    private static readonly TimeSpan OrphanAge = TimeSpan.FromHours(1);

    // subcarpetas de cada equipo que tienen un archivo por muestra
    private static readonly string[] PerSampleFolders = { "json", "xml", "samples", "reports", "curves" };

    private readonly string _dbDir;
    private readonly string _recentDir;
    private readonly IConfigStore _config;
    private readonly TimeProvider _time;
    private readonly Action<string>? _log;

    public StorageMaintenance(string dbDir, string recentDir, IConfigStore config, TimeProvider? time = null, Action<string>? log = null)
    {
        _dbDir = dbDir;
        _recentDir = recentDir;
        _config = config;
        _time = time ?? TimeProvider.System;
        _log = log;
    }

    public sealed record Result(int OrphanTemporaries, int OldHistoryFiles, int UnknownFiles)
    {
        public int Total => OrphanTemporaries + OldHistoryFiles + UnknownFiles;
    }

    public Result Run()
    {
        var cfg = _config.Snapshot();
        var now = _time.GetUtcNow().UtcDateTime;

        // 1) temporales huerfanos: en las carpetas propias y en las que mira el LIMS
        var roots = new List<string> { _dbDir, _recentDir };
        roots.AddRange(cfg.InstrumentRoutes.Values.Select(r => r.HotFolderDir).Where(d => !string.IsNullOrWhiteSpace(d))!);
        foreach (var inst in cfg.Instruments.Values)
            roots.AddRange(new[] { inst.HotFolderDir, inst.OutputDir, inst.RecentDir }.Where(d => !string.IsNullOrWhiteSpace(d))!);
        var orphans = roots.Distinct(StringComparer.OrdinalIgnoreCase).Sum(root => AtomicWriter.SweepOrphans(root, now - OrphanAge));

        // 2) historico: solo si se configuro un plazo. De fabrica no se borra nada.
        var oldHistory = 0;
        if (cfg.General.HistoryKeepDays > 0 && Directory.Exists(_dbDir))
        {
            var limit = now.AddDays(-cfg.General.HistoryKeepDays);
            foreach (var instrumentDir in SafeDirectories(_dbDir).Where(d => !Path.GetFileName(d).StartsWith('_')))
                foreach (var sub in PerSampleFolders)
                    oldHistory += DeleteOlderThan(Path.Combine(instrumentDir, sub), limit);
        }

        // 3) copias de mensajes no reconocidos: quedan las ultimas de cada grupo
        var unknown = 0;
        var unknownRoot = Path.Combine(_dbDir, "_unknown");
        if (cfg.General.UnknownKeep > 0 && Directory.Exists(unknownRoot))
            foreach (var bucket in SafeDirectories(unknownRoot))
                unknown += ExportPaths.KeepNewest(bucket, UnknownPayloadWriter.FilesPerMessage * (int)cfg.General.UnknownKeep);

        var result = new Result(orphans, oldHistory, unknown);
        if (result.Total > 0)
            _log?.Invoke($"limpieza de carpetas: {orphans} temporal(es) huérfano(s), {oldHistory} archivo(s) del histórico vencidos, {unknown} copia(s) de mensajes no reconocidos");
        return result;
    }

    private static IEnumerable<string> SafeDirectories(string dir)
    {
        try { return Directory.GetDirectories(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<string>(); }
    }

    private static int DeleteOlderThan(string dir, DateTime limitUtc)
    {
        var deleted = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (var file in new DirectoryInfo(dir).GetFiles())
            {
                if (file.LastWriteTimeUtc >= limitUtc) continue;
                try { file.Delete(); deleted++; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se reintenta en la proxima pasada */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se reintenta en la proxima pasada */ }
        return deleted;
    }
}
