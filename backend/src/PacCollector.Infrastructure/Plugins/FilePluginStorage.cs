using System.Globalization;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Plugins;

// guarda las especificaciones de plugins del usuario como archivos .json, una
// carpeta por tipo. Al pisar una existente deja una copia ".bak-<fecha>" al lado.
public sealed class FilePluginStorage : IPluginStorage
{
    private readonly string _limsDir;
    private readonly string _printDir;

    public FilePluginStorage(string limsDir, string printDir)
    {
        _limsDir = limsDir;
        _printDir = printDir;
    }

    public bool Exists(PluginKind kind, string pluginId) => File.Exists(PathFor(kind, pluginId));

    public PluginSaveReceipt Save(PluginKind kind, string pluginId, string json)
    {
        var dir = DirFor(kind);
        var path = PathFor(kind, pluginId);
        string? backupPath = null;

        try
        {
            Directory.CreateDirectory(dir);

            if (File.Exists(path))
            {
                var ts = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                backupPath = path + ".bak-" + ts;
                File.Copy(path, backupPath, overwrite: true);
            }

            File.WriteAllText(path, json);
            return new PluginSaveReceipt(kind, pluginId, ReplacedPrevious: backupPath is not null, BackupToken: backupPath);
        }
        catch
        {
            Restore(path, backupPath);
            throw;
        }
    }

    public void Undo(PluginSaveReceipt receipt)
        => Restore(PathFor(receipt.Kind, receipt.PluginId), receipt.BackupToken);

    public void Delete(PluginKind kind, string pluginId) => File.Delete(PathFor(kind, pluginId));

    private static void Restore(string path, string? backupPath)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best-effort */ }
        if (backupPath is not null && File.Exists(backupPath))
        {
            try { File.Copy(backupPath, path, overwrite: true); } catch { /* best-effort */ }
        }
    }

    private string DirFor(PluginKind kind) => kind == PluginKind.Lims ? _limsDir : _printDir;

    private string PathFor(PluginKind kind, string pluginId)
        => Path.Combine(DirFor(kind), SafeFilename(pluginId) + ".json");

    // el id viene de afuera: solo letras, numeros, guion y guion bajo llegan al nombre de archivo
    private static string SafeFilename(string pluginId)
    {
        var clean = new string(pluginId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        return string.IsNullOrEmpty(clean) ? "plugin" : clean;
    }
}
