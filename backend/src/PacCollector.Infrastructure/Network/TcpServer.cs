// ══════════════════════════════════════════════════════════════════════════════
// TcpServer — el "ENVÍO FORMAL DE DATOS".
// TCP es como una LLAMADA TELEFÓNICA: se establece una conexión firme, los datos
// llegan en orden y completos. Después del ACK por UDP, el equipo abre una conexión
// TCP a :9980 y manda:  { JSON de la muestra } + un byte 0x00 (NUL) que marca el final.
// Nosotros leemos, procesamos (llamando al pipeline) y respondemos el checksum.
//
// ★ ACÁ ES DONDE LA RED SE CONECTA CON LA APLICACIÓN: _receiveSample.ExecuteAsync ★
// ══════════════════════════════════════════════════════════════════════════════
// LEYENDA:  [C#] = palabra del lenguaje   [.NET] = de Microsoft   [NUESTRO] = nuestro
// ══════════════════════════════════════════════════════════════════════════════
using System.Net;           // [.NET] IPEndPoint
using System.Net.Sockets;   // [.NET] TcpListener, TcpClient, NetworkStream
using System.Text;          // [.NET] Encoding
using PacCollector.Application.UseCases;   // [NUESTRO] ReceiveSampleUseCase
using PacCollector.Domain.ValueObjects;    // [NUESTRO] PacChecksum

namespace PacCollector.Infrastructure.Network;

public sealed class TcpServer
{
    private readonly IPEndPoint _bindAddr;                 // [.NET] dónde escuchar (ej 0.0.0.0:9980)
    private readonly ReceiveSampleUseCase _receiveSample;  // [NUESTRO] el use case que arranca el pipeline
    private readonly NetLog? _log;                 // [NUESTRO] para registrar, con nivel
    private readonly MarkInstrumentSeenUseCase? _markSeen;   // [NUESTRO] anota que el equipo dio señales de vida

    // cuanto esperar el siguiente tramo de un mensaje, y tamaño maximo aceptado.
    // Salen de la configuracion (antes estaban fijos en el codigo).
    private readonly int _readTimeoutMs;
    private readonly int _maxMessageBytes;
    private readonly TimeSpan _shutdownGrace;

    public TcpServer(
        IPEndPoint bindAddr,
        ReceiveSampleUseCase receiveSample,
        NetLog? log = null,
        int readTimeoutMs = Protocol.TcpReadTimeoutMs,
        int maxMessageBytes = Protocol.MaxMessageBytes,
        int shutdownGraceMs = 10_000,
        MarkInstrumentSeenUseCase? markSeen = null)
    {
        _markSeen = markSeen;
        _bindAddr = bindAddr;
        _receiveSample = receiveSample;
        _log = log;
        _readTimeoutMs = readTimeoutMs;
        _maxMessageBytes = maxMessageBytes;
        _shutdownGrace = TimeSpan.FromMilliseconds(Math.Max(0, shutdownGraceMs));
    }

    // ─── EL LOOP QUE ACEPTA CONEXIONES ────────────────────────────────────────
    public async Task RunAsync(CancellationToken ct)
    {
        var listener = new TcpListener(_bindAddr);          // TcpListener [.NET] = "el que atiende el teléfono"
        listener.Start();                                   // empezar a aceptar llamadas
        await RunAsync(listener, ct).ConfigureAwait(false);
    }

    // igual que RunAsync(ct), pero con el puerto ya abierto por quien llama.
    // Asi, si el puerto esta ocupado, el error aparece al arrancar y no se pierde.
    public async Task RunAsync(TcpListener listener, CancellationToken ct)
    {
        _log?.Invoke($"TCP listening on {_bindAddr}");
        var connections = new ConnectionTracker();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;                           // TcpClient [.NET] = una conexión con un equipo
                try { client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                // └─ AcceptTcpClientAsync [.NET] = ESPERA a que un equipo se conecte
                catch (OperationCanceledException) { break; }
                // se atiende SIN esperarla, para poder aceptar otras al mismo tiempo, pero queda
                // anotada: al detener el servidor se espera a que termine. La conexión recibe su
                // propia señal de corte, que solo se dispara si se vence el plazo de espera.
                connections.Run(token => HandleConnectionAsync(client, token));
            }
        }
        finally
        {
            listener.Stop();                                // ya no se aceptan conexiones nuevas
            var cut = await connections.DrainAsync(_shutdownGrace).ConfigureAwait(false);
            if (cut > 0) _log?.Invoke($"TCP: al detener se cortaron {cut} conexión(es) que no terminaron a tiempo");
        }
    }

    // ─── ATENDER UNA CONEXIÓN (una muestra) ───────────────────────────────────
    private async Task HandleConnectionAsync(TcpClient client, CancellationToken ct)
    {
        var remote = client.Client.RemoteEndPoint as IPEndPoint;   // quién se conectó
        var remoteIp = remote?.Address.ToString();                 // su IP como texto
        // una linea por conexion llenaba el registro: hay equipos que abren una cada pocos segundos
        _log?.Invoke($">>> TCP CONNECTED from {remote}", NetLogLevel.Debug);

        try
        {
            using (client)                                         // using [C#] = cerrar la conexión al terminar
            {
                // la conexion sola ya dice que el equipo esta vivo, mande algo o no
                if (_markSeen is not null) await _markSeen.ExecuteAsync(remoteIp, ct).ConfigureAwait(false);
                using var stream = client.GetStream();             // NetworkStream [.NET] = el "caño" por donde fluyen los bytes
                var buf = await MessageFraming.ReadMessageAsync(stream, _readTimeoutMs, _maxMessageBytes, ct).ConfigureAwait(false);

                // algunos equipos abren la conexion cada pocos segundos sin mandar nada,
                // como prueba de vida. Eso no es un mensaje: se cierra sin procesar ni responder.
                if (buf.Length == 0) return;
                _log?.Invoke($"TCP {remote}: llegó un mensaje de {buf.Length} bytes");
                // └─ leer todos los bytes hasta el 0x00 (la muestra completa). Método abajo.

                TcpLimsResponse response;                          // [NUESTRO] la respuesta a devolver
                try
                {
                    // ★★ ACÁ LA RED LLAMA A LA APLICACIÓN ★★
                    var checksum = await _receiveSample.ExecuteAsync(buf, remoteIp, ct).ConfigureAwait(false);
                    // └─ ExecuteAsync [NUESTRO] = corre TODO el pipeline (parsear, guardar, evento)
                    //    y devuelve el checksum que el equipo espera.
                    response = TcpLimsResponse.Ok(checksum.AsString);   // respuesta OK con el checksum
                }
                catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
                {
                    _log?.Invoke($"TCP {remote}: el mensaje no se pudo procesar: {e.GetType().Name}: {e.Message}", NetLogLevel.Error);
                    // aunque el procesamiento falle, SIEMPRE respondemos el checksum del mensaje crudo
                    var checksum = PacChecksum.FromBytes(buf.Span);
                    response = TcpLimsResponse.Nack(checksum.AsString);  // respuesta con NACK (hubo un problema)
                }

                var json = response.ToCompactJson();               // [NUESTRO] la respuesta como JSON compacto
                var bytes = Encoding.UTF8.GetBytes(json);          // texto → bytes
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);   // WriteAsync [.NET] = mandar la respuesta al equipo
                try { client.Client.Shutdown(SocketShutdown.Both); } catch { /* best-effort */ }  // cerrar prolijo
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _log?.Invoke($"TCP {remote}: {e.Message}", NetLogLevel.Warn);            // el try/catch que hace seguro al fire-and-forget
        }
    }
}
