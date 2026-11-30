using System.Net;
using System.Net.Sockets;
using System.Text;
using PacCollector.Application.UseCases;

namespace PacCollector.Infrastructure.Network;

// servidor TCP :631 (puerto IPP estandar). Acepta dos protocolos:
//   - HTTP/IPP: PCs Windows con CUPS lo usan via "Generic / MS Publisher Color Printer"
//   - Raw PCL/HP-GL: equipos PAC viejos (Iris) mandan el job sin envoltura HTTP
// se clasifica con los primeros bytes (sniff de hasta 32) y se rutea.
public sealed class PrintServer
{
    // salen de la configuracion (antes estaban fijos en el codigo)
    private readonly int _readTimeoutMs;
    private readonly int _idleGapMs;
    private readonly TimeSpan _shutdownGrace;
    private const int DetectMinBytes = 32;
    private const int DetectPerReadMs = 300;
    private const int MaxDetectReads = 8;
    private static readonly byte[] Uel = { 0x1B, (byte)'%', (byte)'-', (byte)'1', (byte)'2', (byte)'3', (byte)'4', (byte)'5', (byte)'X' };

    // tamaño maximo de un informe: el mismo de la recepcion por red (general.maxMessageBytes)
    private readonly int _maxBytes;
    private readonly IPEndPoint _bindAddr;
    private readonly ReceivePrintUseCase _receivePrint;
    private readonly NetLog? _log;
    private readonly MarkInstrumentSeenUseCase? _markSeen;

    public PrintServer(
        IPEndPoint bindAddr,
        ReceivePrintUseCase receivePrint,
        NetLog? log = null,
        int readTimeoutMs = 15_000,
        int idleGapMs = 800,
        int shutdownGraceMs = 10_000,
        int maxMessageBytes = Protocol.MaxMessageBytes,
        MarkInstrumentSeenUseCase? markSeen = null)
    {
        _markSeen = markSeen;
        _maxBytes = Math.Clamp(maxMessageBytes, 1024, 64 * 1024 * 1024);
        _shutdownGrace = TimeSpan.FromMilliseconds(Math.Max(0, shutdownGraceMs));
        _readTimeoutMs = Math.Clamp(readTimeoutMs, 500, 300_000);
        _idleGapMs = Math.Clamp(idleGapMs, 50, 60_000);
        _bindAddr = bindAddr;
        _receivePrint = receivePrint;
        _log = log;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var listener = new TcpListener(_bindAddr);
        listener.Start();
        await RunAsync(listener, ct).ConfigureAwait(false);
    }

    // igual que RunAsync(ct), pero con el puerto ya abierto por quien llama
    public async Task RunAsync(TcpListener listener, CancellationToken ct)
    {
        _log?.Invoke($"Print server listening on {_bindAddr} (IPP + raw serial-over-TCP)");
        var connections = new ConnectionTracker();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                // queda anotada: al detener el servidor se espera a que termine
                connections.Run(token => HandleConnectionAsync(client, token));
            }
        }
        finally
        {
            listener.Stop();
            var cut = await connections.DrainAsync(_shutdownGrace).ConfigureAwait(false);
            if (cut > 0) _log?.Invoke($"Print: al detener se cortaron {cut} conexión(es) que no terminaron a tiempo");
        }
    }

    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        var remote = client.Client.RemoteEndPoint as IPEndPoint;
        var remoteIp = remote?.Address.ToString();
        _log?.Invoke($">>> Print connection from {remote}", NetLogLevel.Debug);

        try
        {
            using (client)
            {
                // la conexion sola ya dice que el equipo esta vivo
                if (_markSeen is not null) await _markSeen.ExecuteAsync(remoteIp, ct).ConfigureAwait(false);
                using var stream = client.GetStream();
                var sniff = await SniffAsync(stream, ct).ConfigureAwait(false);
                if (sniff.Length == 0)
                {
                    _log?.Invoke($"Print {remote}: connection closed without data", NetLogLevel.Debug);
                    return;
                }

                switch (PrintClassifier.Classify(sniff))
                {
                    case PrintClassification.Http:
                        await HandleIppAsync(stream, remoteIp, sniff, ct).ConfigureAwait(false);
                        break;
                    case PrintClassification.Raw:
                    case PrintClassification.Indeterminate:
                    default:
                        await HandleRawAsync(stream, remoteIp, sniff, ct).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _log?.Invoke($"Print TCP {remote}: {e.Message}", NetLogLevel.Warn);
        }
    }

    // lee hasta DetectMinBytes o hasta que se decida la clasificacion. Max 8 reads cortos.
    private static async Task<byte[]> SniffAsync(NetworkStream stream, CancellationToken ct)
    {
        var sniff = new List<byte>(64);
        var chunk = new byte[64];
        for (var i = 0; i < MaxDetectReads; i++)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(DetectPerReadMs);
            int n;
            try { n = await stream.ReadAsync(chunk, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
            if (n == 0) break;
            sniff.AddRange(chunk[..n]);
            if (sniff.Count >= DetectMinBytes) break;
            if (PrintClassifier.Classify(sniff.ToArray()) != PrintClassification.Indeterminate) break;
        }
        return sniff.ToArray();
    }

    // raw: acumula bytes hasta encontrar 2 UEL markers (end-of-job) o idle gap o max-bytes
    private async Task HandleRawAsync(NetworkStream stream, string? remoteIp, byte[] head, CancellationToken ct)
    {
        var buf = new List<byte>(8192);
        buf.AddRange(head);
        var chunk = new byte[16_384];
        var uelCount = CountSubseq(buf, Uel);

        while (true)
        {
            if (buf.Count >= _maxBytes)
            {
                _log?.Invoke($"Print raw {remoteIp}: superó el tamaño máximo ({_maxBytes} bytes), se corta", NetLogLevel.Warn);
                break;
            }
            if (uelCount >= 2) break;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_idleGapMs);
            int n;
            try { n = await stream.ReadAsync(chunk, cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { break; }
            if (n == 0) break;

            // scan_start: arrancar un poco antes para no perder UEL que cae sobre el limite
            var before = buf.Count;
            buf.AddRange(chunk[..n]);
            uelCount += CountNewMarkers(buf, before, Uel);
            if (uelCount >= 2) break;
        }

        try { stream.Socket.Shutdown(SocketShutdown.Both); } catch { /* best-effort */ }

        if (buf.Count > 0)
        {
            _log?.Invoke($"Print raw {remoteIp}: end-of-job ({buf.Count} bytes, uelCount={uelCount})");
            // este modo de impresion no tiene respuesta: no hay forma de pedirle al equipo que reenvie
            var outcome = await _receivePrint.ExecuteAsync(buf.ToArray(), remoteIp, ct).ConfigureAwait(false);
            if (outcome == PrintReceiveOutcome.NotStored)
                _log?.Invoke($"Print raw {remoteIp}: EL INFORME NO SE PUDO GUARDAR ({buf.Count} bytes)", NetLogLevel.Error);
        }
    }

    // IPP: lee headers HTTP + body por Content-Length, responde IPP OK y procesa el body
    private async Task HandleIppAsync(NetworkStream stream, string? remoteIp, byte[] head, CancellationToken ct)
    {
        _log?.Invoke($">>> Print/IPP connection from {remoteIp}", NetLogLevel.Debug);   // una impresora de red recibe consultas de estado todo el tiempo

        // el pedido se lee completo, venga con el largo declarado o "en partes", y con tope de tamaño
        IppRequest request;
        try
        {
            request = await IppRequestReader.ReadAsync(stream, head, _readTimeoutMs, _maxBytes, ct).ConfigureAwait(false);
        }
        catch (PacCollector.Domain.Errors.MalformedMessageException e)
        {
            _log?.Invoke($"Print {remoteIp}: pedido IPP incompleto o demasiado grande: {e.Message}", NetLogLevel.Warn);
            await RespondAsync(stream, remoteIp, IppResponseBuilder.BuildError(new byte[] { 0, 0, 0, 1 }), ct).ConfigureAwait(false);
            return;
        }

        // solo los trabajos de impresion traen un informe. Una consulta de estado de la
        // impresora se contesta y nada mas: antes se procesaba como si fuera un informe y
        // dejaba un archivo en la carpeta de desconocidos por cada consulta.
        var outcome = PrintReceiveOutcome.Kept;
        if (request.CarriesDocument)
        {
            // PRIMERO se guarda el informe y DESPUES se le contesta al equipo. Antes era al
            // reves: el equipo recibia "recibido", no reintentaba, y si el guardado fallaba
            // el informe se perdia.
            outcome = await _receivePrint.ExecuteAsync(request.Body, remoteIp, ct).ConfigureAwait(false);
            if (outcome == PrintReceiveOutcome.NotStored)
                _log?.Invoke($"Print {remoteIp}: el informe no se pudo guardar; se le responde error al equipo", NetLogLevel.Error);
        }

        var response = outcome == PrintReceiveOutcome.NotStored
            ? IppResponseBuilder.BuildError(request.RequestId)
            : IppResponseBuilder.BuildOk(request.RequestId, request.Host ?? $"127.0.0.1:{_bindAddr.Port}");
        await RespondAsync(stream, remoteIp, response, ct).ConfigureAwait(false);
    }

    private async Task RespondAsync(NetworkStream stream, string? remoteIp, byte[] response, CancellationToken ct)
    {
        try { await stream.WriteAsync(response, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _log?.Invoke($"Print {remoteIp}: write response: {e.Message}", NetLogLevel.Warn);
        }
        try { stream.Socket.Shutdown(SocketShutdown.Both); } catch { /* best-effort */ }
    }

    internal static int IndexOfSubseq(List<byte> haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Count < needle.Length) return -1;
        for (var i = 0; i <= haystack.Count - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }

    // cuantas marcas nuevas aparecieron al agregar bytes a partir de "oldLength".
    // Una marca puede quedar partida entre lo viejo y lo nuevo, asi que se mira desde
    // (largo de la marca - 1) bytes antes. No un byte mas: con uno mas, una marca que
    // estaba completa justo al final de lo viejo se contaba dos veces y el informe se
    // daba por terminado antes de tiempo.
    internal static int CountNewMarkers(List<byte> buffer, int oldLength, byte[] marker)
    {
        var scanStart = Math.Max(0, oldLength - (marker.Length - 1));
        return CountSubseq(buffer.GetRange(scanStart, buffer.Count - scanStart), marker);
    }

    internal static int CountSubseq(List<byte> haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Count < needle.Length) return 0;
        var count = 0;
        var i = 0;
        while (i + needle.Length <= haystack.Count)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) { count++; i += needle.Length; }
            else i++;
        }
        return count;
    }
}
