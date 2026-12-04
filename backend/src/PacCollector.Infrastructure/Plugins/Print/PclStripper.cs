using System.Text;

namespace PacCollector.Infrastructure.Plugins.Print;

// saca los escapes PCL (printer command language) y deja el texto plano del reporte.
// universal: no depende del modelo de equipo. Tambien corta el bloque grafico HP-GL del final.
//
// El bloque grafico empieza con la orden "pasar a modo grafico": el byte ESC seguido de
// "%1B". Antes se buscaba el texto "%1BIN;" DESPUES de sacar los escapes; pero esa
// orden ES un escape, asi que ya se habia consumido y la marca no se encontraba nunca:
// las decenas de KB de dibujo quedaban dentro del texto que se interpreta.
internal static class PclStripper
{
    private const char Esc = '\u001B';
    private const string HpglMarker = "%1BIN;";
    // lo que sigue al ESC en la orden de pasar a modo grafico
    private const string EnterHpgl = "%1B";

    public static string Strip(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        var sb = new StringBuilder(input.Length);
        var i = 0;
        while (i < input.Length)
        {
            var c = input[i];
            if (c == Esc)
            {
                if (i + 1 >= input.Length) break;
                // de aca en adelante es dibujo: no hay mas texto del informe
                if (string.CompareOrdinal(input, i + 1, EnterHpgl, 0, EnterHpgl.Length) == 0) break;
                var param = input[i + 1];
                var paramCode = (uint)param;
                var isParameterized = (paramCode >= 0x21 && paramCode <= 0x2F)
                    || (paramCode >= 0x3C && paramCode <= 0x3F);
                if (isParameterized)
                {
                    i += 2;
                    while (i < input.Length)
                    {
                        var c2 = input[i];
                        var cp = (uint)c2;
                        i++;
                        if ((cp >= 0x40 && cp <= 0x5A) || c2 == '@' || c2 == '^')
                            break;
                    }
                }
                else
                {
                    i += 2;
                }
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        var stripped = sb.ToString();
        var hpglIdx = stripped.IndexOf(HpglMarker, StringComparison.Ordinal);
        return hpglIdx >= 0 ? stripped[..hpglIdx] : stripped;
    }
}
