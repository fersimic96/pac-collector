using System.Text.Json;
using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Config;

// carga settings.json al arrancar, atomic write con tmp + rename + fsync
public sealed class ConfigStore : IConfigStore
{
    private readonly string _path;
    private readonly object _lock = new();
    private AppConfig _config;

    public event EventHandler<AppConfig>? Changed;

    private ConfigStore(string path, AppConfig config)
    {
        _path = path;
        _config = config;
    }

    // si al cargar el archivo estaba dañado, que paso; null si cargo bien
    public string? LoadProblem { get; private set; }

    // Carga la configuracion. Tres casos distintos:
    //   - el archivo no existe: primera vez, valores de fabrica.
    //   - no se puede LEER (lo tiene abierto otro programa, sin permiso): se reintenta
    //     unas veces y, si sigue igual, se lanza ConfigUnreadableException. El programa
    //     no arranca con valores de fabrica, porque el archivo puede estar bien.
    //   - se lee pero el contenido esta dañado: se guarda una copia con otro nombre,
    //     se arranca con valores de fabrica y se deja anotado en LoadProblem.
    public static ConfigStore Load(string path, int readAttempts = 5, int retryDelayMs = 200)
    {
        if (!File.Exists(path))
            return new ConfigStore(path, new AppConfig());

        string raw;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                raw = File.ReadAllText(path);
                break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt >= readAttempts) throw new ConfigUnreadableException(path, e);
                Thread.Sleep(retryDelayMs);
            }
        }

        try
        {
            var cfg = ParseWithMigration(raw);
            return new ConfigStore(path, cfg);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var backup = TryBackupCorrupt(path);
            return new ConfigStore(path, new AppConfig())
            {
                LoadProblem = $"la configuración estaba dañada ({e.Message}); se arrancó con valores de fábrica" +
                              (backup is null ? "" : $" y el archivo dañado quedó guardado como {backup}"),
            };
        }
    }

    public AppConfig Snapshot()
    {
        lock (_lock) return _config.Clone();
    }

    // candado de escritura: una sola modificacion a la vez
    private readonly Lock _writeGate = new();

    public void Replace(AppConfig newConfig)
    {
        lock (_writeGate) ReplaceCore(newConfig);
    }

    public AppConfig Update(Action<AppConfig> change)
    {
        lock (_writeGate)
        {
            var current = Snapshot();
            change(current);
            ReplaceCore(current);
            return current.Clone();
        }
    }

    private void ReplaceCore(AppConfig newConfig)
    {
        var parent = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        // clone defensivo del input asi el caller no puede mutarlo despues de Replace
        var owned = newConfig.Clone();
        var json = JsonSerializer.Serialize(owned, JsonOptions.Pretty);
        var tmp = $"{_path}.{Guid.NewGuid():N}.tmp";

        try
        {
            WriteAtomically(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best-effort cleanup */ }
            throw;
        }

        lock (_lock) _config = owned;
        Changed?.Invoke(this, owned.Clone());
    }

    // serializa el json al tmp con flush a disco antes del rename
    private static void WriteAtomically(string tmp, string content)
    {
        using var fs = new FileStream(
            tmp,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            FileOptions.WriteThrough);
        using var sw = new StreamWriter(fs);
        sw.Write(content);
        sw.Flush();
        fs.Flush(flushToDisk: true);
    }

    private static AppConfig ParseWithMigration(string raw)
    {
        using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

        uint version = AppConfig.CurrentVersion;
        if (doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number)
            version = v.GetUInt32();

        if (version > AppConfig.CurrentVersion)
            throw new InvalidDataException(
                $"settings.json has version {version}, this build supports up to {AppConfig.CurrentVersion}. Update the app first.");

        return JsonSerializer.Deserialize<AppConfig>(raw, JsonOptions.Default)
               ?? new AppConfig();
    }

    // guarda el archivo dañado con otro nombre; devuelve el nombre, o null si no pudo
    private static string? TryBackupCorrupt(string path)
    {
        try
        {
            var ts = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss");
            var name = Path.GetFileName(path);
            var backup = Path.Combine(Path.GetDirectoryName(path) ?? "", $"{name}.broken-{ts}");
            File.Move(path, backup, overwrite: false);
            return backup;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
