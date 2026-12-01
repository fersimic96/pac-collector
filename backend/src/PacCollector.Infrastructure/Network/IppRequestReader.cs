using System.Globalization;
using System.Net.Sockets;
using System.Text;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Network;

// un pedido de impresion IPP ya leido completo
internal sealed record IppRequest(
    // el cuerpo: encabezado IPP, atributos y, si lo hay, el documento
    byte[] Body,
    // codigo de operacion IPP (bytes 2 y 3 del cuerpo); 0 si el cuerpo es muy corto
    ushort OperationId,
    // numero de pedido, que hay que repetir en la respuesta
    byte[] RequestId,
    // a que direccion y puerto le hablo el equipo (encabezado Host); null si no lo mando
    string? Host = null)
{
    // las operaciones que traen un documento para imprimir
    public const ushort PrintJob = 0x0002;
    public const ushort SendDocument = 0x0006;

    // Operaciones IPP que son CONSULTAS o gestion: no traen ningun informe.
    //   0x0004 validar un trabajo     0x0005 crear un trabajo (sin documento)
    //   0x0008 cancelar un trabajo    0x0009 datos de un trabajo
    //   0x000A lista de trabajos      0x000B datos de la impresora
    private static readonly HashSet<ushort> QueryOperations = new() { 0x0004, 0x0005, 0x0008, 0x0009, 0x000A, 0x000B };

    // true si el cuerpo empieza como un pedido IPP (version 1.x o 2.x)
    private bool LooksLikeIpp => Body.Length >= 8 && Body[0] is 1 or 2 && Body[1] <= 2;

    // false SOLO si es, sin duda, una consulta: un pedido IPP bien formado cuya operacion
    // esta en la lista de arriba. Todo lo demas se trata como un informe y se guarda: un
    // trabajo de impresion, una operacion que no se conoce, o un cuerpo que no es IPP
    // (hay equipos y herramientas que mandan el informe directamente como cuerpo del
    // pedido). Ante la duda no se descarta nada.
    public bool CarriesDocument => Body.Length > 0 && !(LooksLikeIpp && QueryOperations.Contains(OperationId));
}

// Lee un pedido IPP, que viaja dentro de un pedido HTTP. Entiende las dos formas
// en que HTTP manda el cuerpo:
//   - con el largo declarado (Content-Length)
//   - "en partes" (Transfer-Encoding: chunked), sin largo declarado
// Antes solo se entendia la primera: un informe mandado en partes se cortaba.
internal static class IppRequestReader
{
    private const int HeadersMax = 65_536;
    private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();
    private static readonly byte[] Continue100 = "HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray();

    // "head" son los bytes que ya se leyeron de la conexion. Lanza
    // MalformedMessageException si el pedido esta incompleto o supera maxBodyBytes.
    public static async Task<IppRequest> ReadAsync(
        NetworkStream stream, byte[] head, int readTimeoutMs, int maxBodyBytes, CancellationToken ct)
    {
        var source = new BufferedSource(stream, head, readTimeoutMs);

        // encabezados HTTP
        int headersEnd;
        while ((headersEnd = PrintServer.IndexOfSubseq(source.Buffer, HeaderTerminator)) < 0)
        {
            if (source.Buffer.Count >= HeadersMax) throw new MalformedMessageException("HTTP headers too long");
            if (!await source.ReadMoreAsync(ct).ConfigureAwait(false))
                throw new MalformedMessageException("no HTTP headers terminator received");
        }
        var headers = ParseHeaders(Encoding.ASCII.GetString(source.Buffer.GetRange(0, headersEnd).ToArray()));
        source.Position = headersEnd + HeaderTerminator.Length;

        // algunos clientes esperan este permiso antes de mandar el cuerpo
        if (headers.TryGetValue("expect", out var expect) && expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
            await stream.WriteAsync(Continue100, ct).ConfigureAwait(false);

        byte[] body;
        if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            body = await ReadChunkedAsync(source, maxBodyBytes, ct).ConfigureAwait(false);
        }
        else
        {
            var length = headers.TryGetValue("content-length", out var cl)
                && int.TryParse(cl, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
            if (length > maxBodyBytes) throw new MalformedMessageException($"IPP body larger than {maxBodyBytes} bytes");
            body = await source.TakeAsync(length, ct).ConfigureAwait(false);
        }

        var operation = body.Length >= 4 ? (ushort)((body[2] << 8) | body[3]) : (ushort)0;
        var requestId = body.Length >= 8 ? body[4..8] : new byte[] { 0, 0, 0, 1 };
        var host = headers.TryGetValue("host", out var h) && IsPlainHost(h) ? h : null;
        return new IppRequest(body, operation, requestId, host);
    }

    // el encabezado Host viene de afuera: solo se acepta si es una direccion simple
    private static bool IsPlainHost(string host)
        => host.Length is > 0 and <= 255
           && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':' or '[' or ']');

    // cuerpo "en partes": cada parte viene precedida por su largo en hexadecimal,
    // y una parte de largo cero marca el final
    private static async Task<byte[]> ReadChunkedAsync(BufferedSource source, int maxBodyBytes, CancellationToken ct)
    {
        var body = new List<byte>(8192);
        while (true)
        {
            var sizeLine = await source.TakeLineAsync(ct).ConfigureAwait(false);
            var hex = sizeLine.Split(';')[0].Trim();
            if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
                throw new MalformedMessageException($"bad chunk size '{sizeLine}'");
            if (size == 0) break;

            if (body.Count + size > maxBodyBytes) throw new MalformedMessageException($"IPP body larger than {maxBodyBytes} bytes");
            body.AddRange(await source.TakeAsync(size, ct).ConfigureAwait(false));
            await source.TakeLineAsync(ct).ConfigureAwait(false);   // el salto de linea que cierra la parte
        }
        return body.ToArray();
    }

    private static Dictionary<string, string> ParseHeaders(string text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n').Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }
        return headers;
    }

    // lo ya leido de la conexion, mas la posibilidad de pedir mas
    private sealed class BufferedSource
    {
        private readonly NetworkStream _stream;
        private readonly int _timeoutMs;
        private readonly byte[] _chunk = new byte[16_384];

        public List<byte> Buffer { get; } = new(8192);
        public int Position { get; set; }

        public BufferedSource(NetworkStream stream, byte[] head, int timeoutMs)
        {
            _stream = stream;
            _timeoutMs = timeoutMs;
            Buffer.AddRange(head);
        }

        // false si no llego nada mas (se cerro la conexion o se vencio la espera)
        public async Task<bool> ReadMoreAsync(CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_timeoutMs);
            int n;
            try { n = await _stream.ReadAsync(_chunk, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
            if (n <= 0) return false;
            Buffer.AddRange(_chunk.AsSpan(0, n).ToArray());
            return true;
        }

        public async Task<byte[]> TakeAsync(int count, CancellationToken ct)
        {
            while (Buffer.Count - Position < count)
                if (!await ReadMoreAsync(ct).ConfigureAwait(false))
                    throw new MalformedMessageException(
                        $"connection ended with {Buffer.Count - Position} of {count} bytes received");
            var bytes = Buffer.GetRange(Position, count).ToArray();
            Position += count;
            return bytes;
        }

        public async Task<string> TakeLineAsync(CancellationToken ct)
        {
            while (true)
            {
                for (var i = Position; i + 1 < Buffer.Count; i++)
                {
                    if (Buffer[i] != (byte)'\r' || Buffer[i + 1] != (byte)'\n') continue;
                    var line = Encoding.ASCII.GetString(Buffer.GetRange(Position, i - Position).ToArray());
                    Position = i + 2;
                    return line;
                }
                if (Buffer.Count - Position > 1024) throw new MalformedMessageException("chunk size line too long");
                if (!await ReadMoreAsync(ct).ConfigureAwait(false))
                    throw new MalformedMessageException("connection ended inside a chunked body");
            }
        }
    }
}
