using System.Globalization;
using System.Text;

namespace PacCollector.Infrastructure.Filesystem;

// Protege un valor que viene del equipo antes de escribirlo en un archivo.
//
// El operador, el identificador de la muestra o el programa los escribe una
// persona en el equipo: pueden traer una coma ("Salcedo, Bruno"), un punto y
// coma, comillas o un salto de linea. Escritos tal cual, corren las columnas o
// parten la fila. Aca esta, en un solo lugar, como se protege cada formato;
// todos los archivos de salida pasan por estas funciones.
internal static class FieldGuard
{
    // Para archivos CSV. Si el valor trae el separador, comillas o un salto de
    // linea, va entre comillas y las comillas de adentro se duplican (la regla
    // de siempre de CSV, RFC 4180). Si no trae nada de eso, queda igual.
    internal static string Csv(string? value, char delimiter)
    {
        var s = value ?? string.Empty;
        if (s.IndexOfAny([delimiter, '"', '\n', '\r']) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    // Para archivos de texto con un dato por linea, que no admiten comillas: el
    // valor no puede partir la linea. Los saltos de linea y demas caracteres de
    // control pasan a ser un espacio (un "\r\n" es un solo espacio).
    internal static string SingleLine(string? value)
    {
        var s = value ?? string.Empty;
        var clean = true;
        foreach (var c in s)
            if (char.IsControl(c) && c != '\t') { clean = false; break; }
        if (clean) return s;

        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (!char.IsControl(c) || c == '\t') { sb.Append(c); continue; }
            if (c == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++;
            sb.Append(' ');
        }
        return sb.ToString();
    }

    // Para el texto clasico de LIMS: CLAVE{separador}VALOR{separador}. Tampoco
    // admite comillas, asi que el separador no puede aparecer dentro del valor:
    // se reemplaza por un espacio. Asi el LIMS lee siempre la misma cantidad de
    // columnas.
    internal static string Delimited(string? value, string delimiter)
    {
        var s = SingleLine(value);
        return delimiter.Length == 0 || delimiter == " " ? s : s.Replace(delimiter, " ");
    }

    // Para archivos que se abren con una planilla de calculo: un texto que
    // empieza con = + - o @ se toma como formula. Se le antepone un apostrofo,
    // que la planilla no muestra. Un numero ("-12.5") no se toca.
    internal static string NoFormula(string? value)
    {
        var s = value ?? string.Empty;
        if (s.Length == 0 || "=+-@".IndexOf(s[0]) < 0) return s;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return s;
        return "'" + s;
    }
}
