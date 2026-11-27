using System.Text;

namespace PacCollector.Domain.ValueObjects;

// convierte los bytes de un mensaje en texto.
//
// Los equipos deberian mandar UTF-8, pero algunos (el OptiFuel, que corre sobre
// Windows) mandan los simbolos como "°" en la codificacion de Windows. Por eso
// se prueba UTF-8 estricto y, si no es valido, se lee como Latin-1, que acepta
// cualquier byte y coincide con Windows para esos simbolos.
public static class MessageText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Decode(ReadOnlySpan<byte> raw)
    {
        // algunos programas anteponen la marca de orden de bytes de UTF-8
        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            raw = raw[3..];

        try
        {
            return StrictUtf8.GetString(raw);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(raw);
        }
    }
}
