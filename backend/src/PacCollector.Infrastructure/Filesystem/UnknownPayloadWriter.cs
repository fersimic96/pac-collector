using System.Globalization;
using System.Text;
using System.Text.Json;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Config;

namespace PacCollector.Infrastructure.Filesystem;

// deja como archivo una copia de cada mensaje que no se pudo atribuir a ningun
// plugin, con un archivo al lado que dice de donde vino y por que no se proceso.
// El mensaje tambien queda en la base (IRawMessageStore): esta copia es para
// quien revise la carpeta a mano.
internal sealed class UnknownPayloadWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // cada mensaje deja dos archivos: el mensaje y sus datos
    public const int FilesPerMessage = 2;

    private readonly string _unknownRoot;
    // cuantos mensajes se conservan por grupo; 0 = sin limite
    private readonly Func<int> _keep;

    // cuantas carpetas de tipos distintos puede haber, y a donde va lo que llega despues
    public const int MaxTypeFolders = 50;
    public const string OverflowFolder = "_otros";

    private int FolderCount()
    {
        try { return Directory.Exists(_unknownRoot) ? Directory.GetDirectories(_unknownRoot).Length : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    public UnknownPayloadWriter(string unknownRoot, Func<int>? keep = null)
    {
        _unknownRoot = unknownRoot;
        _keep = keep ?? (() => 0);
    }

    public async Task<UnknownPayloadSaved> WriteAsync(
        ReadOnlyMemory<byte> raw,
        string? analyzerType,
        string? sourceIp,
        string reason,
        DateTimeOffset receivedAt,
        CancellationToken ct = default)
    {
        // separa por tipo, o _invalid si los bytes no son UTF-8 ni JSON, o _untyped si JSON sin AnalyzerType
        string bucket;
        if (!string.IsNullOrWhiteSpace(analyzerType))
            bucket = SafeFilename.Sanitize(analyzerType.Trim()).AsString;
        else
            bucket = LooksLikeJson(raw.Span) ? "_untyped" : "_invalid";

        var unknownRoot = Path.Combine(_unknownRoot, bucket);
        // El tipo lo escribe quien manda el mensaje: sin tope, cada texto distinto creaba una
        // carpeta nueva. Pasado el tope, los tipos nuevos van todos a una misma carpeta.
        if (!Directory.Exists(unknownRoot) && FolderCount() >= MaxTypeFolders)
            unknownRoot = Path.Combine(_unknownRoot, OverflowFolder);
        Directory.CreateDirectory(unknownRoot);

        var ts = receivedAt.ToString("yyyyMMdd_HHmmss_fff", Inv);
        var ipPart = sourceIp?.Replace('.', '_').Replace(':', '-') ?? "noip";

        var isText = IsValidUtf8(raw.Span);
        var ext = isText ? "json" : "bin";
        var payloadPath = Path.Combine(unknownRoot, $"{ts}_{ipPart}.{ext}");

        await AtomicWriter.WriteAllBytesAsync(payloadPath, raw, ct);

        var meta = new
        {
            received_at = receivedAt.ToString("o", Inv),
            analyzer_type = analyzerType,
            source_ip = sourceIp,
            reason,
            bytes = raw.Length,
            is_text = isText,
        };
        var metaPath = Path.Combine(unknownRoot, $"{ts}_{ipPart}.meta.json");
        try
        {
            var metaJson = JsonSerializer.Serialize(meta, JsonOptions.Pretty);
            await AtomicWriter.WriteAllTextAsync(metaPath, metaJson, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { /* metadata is best-effort */ }

        // quedan solo los ultimos: el mensaje original esta siempre en la base de datos
        if (_keep() is > 0 and var keep) ExportPaths.KeepNewest(unknownRoot, keep * FilesPerMessage);

        return new UnknownPayloadSaved(payloadPath);
    }

    // ── helpers de ruta ──

    private static bool LooksLikeJson(ReadOnlySpan<byte> raw)
    {
        if (!IsValidUtf8(raw)) return false;
        try
        {
            using var doc = JsonDocument.Parse(raw.ToArray());
            return true;
        }
        catch { return false; }
    }

    // UTF8 estricto (lanza si hay bytes invalidos), Encoding.UTF8 por default los reemplaza con ?
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static bool IsValidUtf8(ReadOnlySpan<byte> raw)
    {
        try
        {
            _ = StrictUtf8.GetString(raw);
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }
}
