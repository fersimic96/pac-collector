using System.Net.Sockets;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Network;

// decide donde termina un mensaje que llega por TCP.
//
// Un mensaje esta completo cuando pasa lo primero de esto:
//   - llega el byte 0x00 (asi terminan los Opti clasicos)
//   - lo recibido es un objeto JSON completo: se cerro la ultima llave
//     (asi termina el OptiFuel, que no manda el 0x00)
//   - el equipo cierra la conexion
//   - pasa el tiempo de espera sin que llegue nada mas
//
// Antes solo se miraba el 0x00: un equipo que no lo manda quedaba esperando el
// tiempo de espera completo en cada envio.
public static class MessageFraming
{
    public static async Task<ReadOnlyMemory<byte>> ReadMessageAsync(
        NetworkStream stream,
        int readTimeoutMs,
        int maxMessageBytes,
        CancellationToken ct)
    {
        var buf = new List<byte>(8192);
        var chunk = new byte[Protocol.TcpReadChunk];
        var scanner = new JsonObjectScanner();

        while (true)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(readTimeoutMs);
            int read;
            try
            {
                read = await stream.ReadAsync(chunk, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break;   // se acabo el tiempo de espera: lo que llego es el mensaje
            }
            if (read == 0) break;   // el equipo cerro la conexion

            var nul = Array.IndexOf(chunk, Protocol.NullTerminator, 0, read);
            var take = nul >= 0 ? nul : read;

            if (buf.Count + take > maxMessageBytes)
                throw new MalformedMessageException($"message larger than {maxMessageBytes} bytes");

            var complete = nul >= 0;
            for (var i = 0; i < take; i++)
            {
                buf.Add(chunk[i]);
                if (scanner.Feed(chunk[i])) { complete = true; break; }
            }
            if (complete) break;
        }
        return buf.ToArray();
    }

    // va mirando los bytes de a uno y avisa cuando se cerro el objeto JSON que
    // abrio el mensaje. Entiende los textos entre comillas, para no contar las
    // llaves que esten adentro de un texto.
    public struct JsonObjectScanner
    {
        private int _depth;
        private bool _started;
        private bool _notJson;
        private bool _inString;
        private bool _escaped;

        // devuelve true cuando el byte recibido cierra el objeto
        public bool Feed(byte b)
        {
            if (_notJson) return false;

            if (!_started)
            {
                if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0xEF or 0xBB or 0xBF) return false;
                if (b != (byte)'{') { _notJson = true; return false; }   // no es un objeto JSON: no se adivina el final
                _started = true;
                _depth = 1;
                return false;
            }

            if (_inString)
            {
                if (_escaped) _escaped = false;
                else if (b == (byte)'\\') _escaped = true;
                else if (b == (byte)'"') _inString = false;
                return false;
            }

            switch (b)
            {
                case (byte)'"': _inString = true; break;
                case (byte)'{': _depth++; break;
                case (byte)'}':
                    _depth--;
                    if (_depth == 0) return true;
                    break;
            }
            return false;
        }
    }
}
