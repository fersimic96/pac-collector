using System.Globalization;
using System.Text;

namespace PacCollector.Domain.Corrections;

// en que termino la busqueda del punto de muestreo en un texto
public sealed record SamplePointMatch(IReadOnlyList<string> PointIds)
{
    public bool IsUnique => PointIds.Count == 1;
    public bool IsAmbiguous => PointIds.Count > 1;
    public string? PointId => IsUnique ? PointIds[0] : null;
}

// RECONOCE EL PUNTO DE MUESTREO en lo que escribio el operador.
//
// El operador carga el identificador a mano en el equipo, asi que el mismo punto
// llega como "PB11", "pb11", "PB-11" o "PB 11", y a veces con algo mas alrededor
// ("tk 111 alc", "TK 109ALC"). Con la comparacion exacta que usaba el script del
// laboratorio, cualquier variacion dejaba el dato sin corregir sin que nadie se
// enterara.
//
// Como se compara:
//   1. Mayusculas y sin tildes.
//   2. El texto se parte en tramos: por espacios y signos, y en cada cambio
//      entre letra y numero. "tk 111 alc" -> TK, 111, ALC.
//   3. Se arman tambien los tramos vecinos pegados: TK111, 111ALC, TK111ALC.
//   4. Un punto coincide si alguno de sus nombres es igual a un tramo o a una
//      de esas combinaciones.
//
// Tres cuidados para no reconocer un punto donde no lo hay:
//   - No se pegan tramos separados por punto, coma, barra o dos puntos: ahi suele
//     haber una fecha o un decimal ("20.11" no es "2011").
//   - No se pegan dos numeros seguidos ("10 9" no es "109").
//   - Un nombre no puede empezar en el medio de una palabra: "PB111" no es el
//     tanque "111" (es PB11 con un digito de mas). Si puede tener algo pegado
//     despues: "TK 109ALC" es el tanque 109.
//
// NUNCA SE ADIVINA: si no coincide ninguno, o coinciden dos puntos distintos, lo
// dice. Quien llama decide retener la muestra.
public static class SamplePointMatcher
{
    public static SamplePointMatch Match(string? text, IReadOnlyList<SamplePointDefinition> points)
    {
        var candidates = Candidates(text);
        var found = new List<string>();
        foreach (var point in points)
        {
            if (point.Names.Any(name => candidates.Contains(Normalize(name))))
                found.Add(point.Id);
        }
        return new SamplePointMatch(found);
    }

    // un nombre de punto, como se compara: mayusculas, sin tildes y solo letras y numeros
    public static string Normalize(string? name)
        => string.Concat(Segments(name).SelectMany(segment => segment.Select(token => token.Text)));

    // todo lo que, dentro del texto, puede ser el nombre de un punto
    private static HashSet<string> Candidates(string? text)
    {
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        foreach (var segment in Segments(text))
        {
            for (var start = 0; start < segment.Count; start++)
            {
                // un nombre no empieza en el medio de una palabra
                if (segment[start].GluedToPrevious) continue;

                var joined = new StringBuilder();
                for (var end = start; end < segment.Count; end++)
                {
                    // dos numeros seguidos no se pegan
                    if (end > start && IsNumber(segment[end - 1].Text) && IsNumber(segment[end].Text)) break;
                    joined.Append(segment[end].Text);
                    candidates.Add(joined.ToString());
                }
            }
        }
        return candidates;
    }

    // un tramo del texto. GluedToPrevious: venia pegado al tramo anterior, sin espacio
    // ni guion en el medio ("PB111" -> PB, y 111 pegado).
    private readonly record struct Token(string Text, bool GluedToPrevious);

    // Parte el texto en segmentos (separados por punto, coma, barra, dos puntos...)
    // y cada segmento en tramos de solo letras o solo numeros.
    private static List<List<Token>> Segments(string? text)
    {
        var segments = new List<List<Token>>();
        var current = new List<Token>();
        var token = new StringBuilder();
        var glued = false;       // el tramo que se esta armando viene pegado al anterior

        void EndToken(bool nextIsGlued)
        {
            if (token.Length > 0)
            {
                current.Add(new Token(token.ToString(), glued));
                token.Clear();
            }
            glued = nextIsGlued;
        }

        void EndSegment()
        {
            EndToken(nextIsGlued: false);
            if (current.Count == 0) return;
            segments.Add(current);
            current = new List<Token>();
        }

        foreach (var c in RemoveAccents(text ?? string.Empty).ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                // un cambio entre letra y numero empieza un tramo nuevo
                if (token.Length > 0 && char.IsDigit(token[^1]) != char.IsDigit(c)) EndToken(nextIsGlued: true);
                token.Append(c);
            }
            else if (c is ' ' or '-' or '_' or '\t')
            {
                EndToken(nextIsGlued: false);   // separa tramos, pero se pueden pegar
            }
            else
            {
                EndSegment();     // punto, coma, barra...: lo de un lado no se pega con lo del otro
            }
        }
        EndSegment();
        return segments;
    }

    private static bool IsNumber(string token) => char.IsDigit(token[0]);

    private static string RemoveAccents(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
