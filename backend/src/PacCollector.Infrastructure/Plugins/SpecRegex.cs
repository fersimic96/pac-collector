using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using PacCollector.Domain.Errors;

namespace PacCollector.Infrastructure.Plugins;

// LAS EXPRESIONES REGULARES QUE TRAE UNA FICHA DE PLUGIN.
//
// Una expresion la escribe quien arma la ficha, y se evalua sobre un texto que
// llega por la red. Dos cuidados:
//
//   - TIEMPO LIMITE. Una expresion mal escrita puede tardar indefinidamente con
//     cierto texto. Sin limite, el procesamiento de los informes de ese equipo
//     quedaba colgado para siempre. Con limite, ese informe se rechaza (queda
//     guardado como mensaje original, con el motivo) y los demas siguen.
//
//   - SE COMPILA UNA SOLA VEZ. Antes se volvia a crear en cada mensaje.
public static class SpecRegex
{
    // cuanto puede tardar una expresion sobre un informe. Un informe pesa unos
    // pocos KB: una expresion sana tarda microsegundos.
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private static readonly ConcurrentDictionary<(string Pattern, RegexOptions Options), Regex?> Cache = new();

    // la expresion compilada, con tiempo limite; null si el texto no es una expresion valida
    public static Regex? Get(string pattern, RegexOptions options = RegexOptions.None)
        => Cache.GetOrAdd((pattern, options), key =>
        {
            try { return new Regex(key.Pattern, key.Options, Timeout); }
            catch (ArgumentException) { return null; }
        });

    // por que una expresion no sirve, o null si esta bien. Para revisar una ficha al cargarla.
    public static string? Problem(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.None, Timeout);
            return null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    // Busca la expresion en el texto. Si se pasa del tiempo limite, el informe se
    // rechaza con un motivo claro en lugar de dejar el programa esperando.
    public static Match Match(Regex regex, string text)
    {
        try
        {
            return regex.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            throw new MalformedMessageException(
                $"una expresión del plugin tardó más de {Timeout.TotalSeconds:0} segundos con este informe y se cortó: {Shorten(regex.ToString())}");
        }
    }

    private static string Shorten(string pattern) => pattern.Length <= 80 ? pattern : pattern[..77] + "...";
}
