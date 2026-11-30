using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace PacCollector.Infrastructure.Network.Poll;

/// <summary>
/// Cliente TCP mínimo para el OptiDist. Conecta al puerto 8825, envía un XML
/// UTF-8 y lee hasta cerrar el sobre <c>&lt;/OptiDist&gt;</c>. No usa TLS, no
/// agrega checksum y no envía ningún comando que no sea de lectura.
/// </summary>
public sealed class OptiDistClient : IAsyncDisposable
{
    public const int DefaultMaxMessageBytes = 1_048_576;
    private const string RootClose = "</OptiDist>";

    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;

    // tamaño maximo de una respuesta del equipo
    private readonly int _maxMessageBytes;

    private OptiDistClient(TcpClient tcp, string host, int port, int maxMessageBytes)
    {
        _maxMessageBytes = Math.Clamp(maxMessageBytes, 1024, 64 * 1024 * 1024);
        _tcp = tcp;
        _stream = tcp.GetStream();
        RemoteHost = host;
        RemotePort = port;
    }

    public string RemoteHost { get; }
    public int RemotePort { get; }

    public static async Task<OptiDistClient> ConnectAsync(
        string host,
        int port,
        TimeSpan connectTimeout,
        CancellationToken ct,
        int maxMessageBytes = DefaultMaxMessageBytes)
    {
        var tcp = new TcpClient
        {
            NoDelay = true,
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(connectTimeout);

        try
        {
            await tcp.ConnectAsync(host, port, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            tcp.Dispose();
            throw new TimeoutException($"OptiDist: timeout conectando a {host}:{port}");
        }
        catch
        {
            tcp.Dispose();
            throw;
        }

        return new OptiDistClient(tcp, host, port, maxMessageBytes);
    }

    public async Task<string> SendReceiveAsync(
        string requestXml,
        TimeSpan receiveTimeout,
        CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(requestXml);
        await _stream.WriteAsync(bytes, ct);
        await _stream.FlushAsync(ct);
        return await ReadCompleteXmlAsync(receiveTimeout, ct);
    }

    private async Task<string> ReadCompleteXmlAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var byteBuffer = new byte[8192];
        var charBuffer = new char[8192];
        var decoder = Encoding.UTF8.GetDecoder();
        var text = new StringBuilder();
        var totalBytes = 0;

        while (true)
        {
            int read;
            try
            {
                read = await _stream.ReadAsync(byteBuffer, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"OptiDist: timeout esperando respuesta de {RemoteHost}:{RemotePort}");
            }

            if (read == 0)
            {
                throw new IOException(
                    $"OptiDist: {RemoteHost}:{RemotePort} cerró la conexión sin XML completo");
            }

            totalBytes += read;
            if (totalBytes > _maxMessageBytes)
                throw new InvalidDataException($"OptiDist: respuesta mayor a {_maxMessageBytes} bytes");

            var chars = decoder.GetChars(byteBuffer, 0, read, charBuffer, 0, flush: false);
            text.Append(charBuffer, 0, chars);

            var current = text.ToString();
            var xmlStart = current.IndexOf("<?xml", StringComparison.Ordinal);
            var xmlEnd = current.IndexOf(RootClose, StringComparison.Ordinal);
            if (xmlStart < 0 || xmlEnd < xmlStart)
                continue;

            var candidate = current.Substring(xmlStart, xmlEnd + RootClose.Length - xmlStart);
            try
            {
                _ = XDocument.Parse(candidate, LoadOptions.None);
                return candidate;
            }
            catch (XmlException)
            {
                // Puede ser un cierre de tag dentro de un valor de texto. Seguimos leyendo.
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _stream.Dispose();
        _tcp.Dispose();
        return ValueTask.CompletedTask;
    }
}
