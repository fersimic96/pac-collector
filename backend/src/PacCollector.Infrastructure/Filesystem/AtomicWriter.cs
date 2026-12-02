using System.Text;

namespace PacCollector.Infrastructure.Filesystem;

// Escritura segura ante cortes: se escribe en un archivo temporal, se fuerza a
// disco y recien entonces se le pone el nombre definitivo. Quien lea el archivo
// lo ve entero o no lo ve.
//
// Es el UNICO lugar que hace esto. Antes estaba escrito tres veces (archivos de
// muestras, configuracion y plugins), y los plugins se escribian sin proteccion.
//
// El temporal va a una subcarpeta ".pac-tmp" de la carpeta de destino, no al
// lado del archivo: asi el LIMS, que mira la carpeta de destino, nunca ve un
// archivo a medio escribir. Tiene que estar en el mismo disco que el destino
// para que el cambio de nombre sea instantaneo.
public static class AtomicWriter
{
    public const string TempFolderName = ".pac-tmp";

    private const int BufferSize = 4096;
    // cuantas veces se reintenta abrir el temporal si otra escritura borro la subcarpeta
    private const int OpenAttempts = 20;
    private static readonly UTF8Encoding Utf8NoBom = new(false, throwOnInvalidBytes: false);

    public static Task WriteAllTextAsync(string path, string content, CancellationToken ct = default)
        => WriteAllBytesAsync(path, Utf8NoBom.GetBytes(content), ct);

    public static async Task WriteAllBytesAsync(string path, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var tmp = TempPathFor(path);
        try
        {
            await using (var fs = Open(tmp, FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await fs.WriteAsync(content, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
        finally
        {
            RemoveTempFolderIfEmpty(tmp);
        }
    }

    // lo mismo, sin async: para la configuracion y los plugins, que se guardan dentro de un candado
    public static void WriteAllText(string path, string content)
    {
        var tmp = TempPathFor(path);
        try
        {
            using (var fs = Open(tmp, FileOptions.WriteThrough))
            {
                var bytes = Utf8NoBom.GetBytes(content);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
        finally
        {
            RemoveTempFolderIfEmpty(tmp);
        }
    }

    // la subcarpeta de temporales no queda cuando ya no tiene nada: en la carpeta que mira
    // el LIMS solo se ven los archivos terminados. Si hay otra escritura en curso, no esta
    // vacia y el borrado no hace nada.
    private static void RemoveTempFolderIfEmpty(string tmp)
    {
        try
        {
            var dir = Path.GetDirectoryName(tmp);
            if (dir is not null && Directory.Exists(dir)) Directory.Delete(dir, recursive: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* no estaba vacia, o la borra la limpieza */ }
    }

    private static string TempPathFor(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var tmpDir = Path.Combine(dir, TempFolderName);
        CreateTempFolder(tmpDir);
        return Path.Combine(tmpDir, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
    }

    // Crea la subcarpeta de temporales. Otra escritura que termina puede estar borrandola en
    // ese mismo instante (RemoveTempFolderIfEmpty), y en Linux la creacion falla entonces con
    // "ya existe" aunque la carpeta ya no este. Se reintenta: en el intento siguiente se crea.
    private static void CreateTempFolder(string tmpDir)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { Directory.CreateDirectory(tmpDir); return; }
            catch (IOException) when (attempt < 20) { Thread.Yield(); }
        }
    }

    // abre el temporal. La subcarpeta puede haber sido borrada por otra escritura que
    // termino justo antes (ver RemoveTempFolderIfEmpty): en ese caso se crea de nuevo.
    //
    // En Linux ese caso no siempre llega como "no existe la carpeta". Si una tercera
    // escritura vuelve a crear la subcarpeta entre el intento fallido y la comprobacion
    // que hace .NET para decidir que error informar, llega como "no existe el archivo".
    // Al crear un archivo nuevo ese error no tiene otro motivo, asi que se trata igual.
    // Lo mostro el CI de GitHub en los dos tests de escrituras simultaneas.
    private static FileStream Open(string tmp, FileOptions options)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, options); }
            catch (IOException e) when ((e is DirectoryNotFoundException or FileNotFoundException) && attempt < OpenAttempts)
            {
                CreateTempFolder(Path.GetDirectoryName(tmp)!);
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* lo borra la limpieza al arrancar */ }
    }

    // Borra los temporales que quedaron de una escritura que no termino (el
    // programa murio a mitad). Busca en "root" y en sus subcarpetas, tanto en las
    // carpetas ".pac-tmp" como los temporales con el formato anterior, que quedaban
    // al lado del archivo. Solo borra los anteriores a "olderThanUtc", para no
    // tocar una escritura en curso. Devuelve cuantos borro.
    public static int SweepOrphans(string? root, DateTime olderThanUtc)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return 0;
        var deleted = 0;
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in Directory.EnumerateFiles(root, "*.tmp", options))
            {
                if (!IsOurTemporary(file)) continue;
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= olderThanUtc) continue;
                    File.Delete(file);
                    deleted++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se reintenta en la proxima pasada */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se reintenta en la proxima pasada */ }
        return deleted;
    }

    // true si el nombre es de un temporal nuestro: "<nombre>.<32 hexadecimales>.tmp".
    // Un .tmp de otro programa no se toca.
    internal static bool IsOurTemporary(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);   // sin ".tmp"
        var dot = name.LastIndexOf('.');
        if (dot < 0) return false;
        var id = name[(dot + 1)..];
        return id.Length == 32 && id.All(Uri.IsHexDigit);
    }
}
