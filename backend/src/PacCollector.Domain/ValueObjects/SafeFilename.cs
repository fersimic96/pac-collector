using System.Text;

namespace PacCollector.Domain.ValueObjects;

// UN TEXTO QUE SE PUEDE USAR COMO NOMBRE DE ARCHIVO O DE CARPETA.
//
// Lo que llega de un equipo (el tipo, el identificador de la muestra) termina en
// el nombre de un archivo. Sin limpiarlo, un tipo de equipo igual a ".." hacia que
// la carpeta se escribiera un nivel mas arriba.
//
// Que se cambia:
//   - los caracteres que no pueden ir en un nombre, y los de control -> "_"
//   - "." y ".." -> "_"
//   - los puntos y espacios del final (Windows los descarta en silencio)
//   - los nombres que Windows reserva (CON, NUL, COM1...) -> con "_" adelante
//   - lo que pasa de MaxLength caracteres se corta
public readonly struct SafeFilename : IEquatable<SafeFilename>
{
    // largo maximo: un nombre mas largo que esto no aporta y puede pasarse del limite del disco
    public const int MaxLength = 100;

    private static readonly HashSet<char> Forbidden =
        [':', '/', '\\', '*', '?', '"', '<', '>', '|', '\n', '\r', '\t'];

    private static readonly HashSet<string> ReservedOnWindows = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly string _value;

    private SafeFilename(string value) => _value = value;

    // Cambia por "_" solo los caracteres que no pueden ir en un nombre (y los de control).
    // Es para un VALOR del equipo que va a formar parte de un nombre de archivo: una
    // muestra "TK 110/20" queda "TK 110_20" y no puede abrir una carpeta.
    public static string ReplaceForbiddenChars(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var sb = new StringBuilder(input.Length);
        foreach (var c in input)
            sb.Append(Forbidden.Contains(c) || char.IsControl(c) ? '_' : c);
        return sb.ToString();
    }

    // keepSpaces: deja los espacios del medio como estan en lugar de pasarlos a "_". IRIS
    // nombra el archivo de LIMS con el nombre de la muestra tal cual ("Tk 110.txt").
    public static SafeFilename Sanitize(string input, bool keepSpaces = false)
    {
        if (string.IsNullOrEmpty(input))
            return new SafeFilename(string.Empty);

        var s = ReplaceForbiddenChars(input);
        if (keepSpaces)
        {
            s = s.Trim();
        }
        else
        {
            while (s.Contains("  ", StringComparison.Ordinal))
                s = s.Replace("  ", " ", StringComparison.Ordinal);

            s = s.Trim().Replace(' ', '_');
        }

        if (s.Length > MaxLength) s = s[..MaxLength];
        // Windows descarta los puntos del final: "informe." y "informe" serian el mismo archivo
        s = keepSpaces ? s.TrimEnd('.', ' ') : s.TrimEnd('.');
        // "." y ".." (y cualquier nombre hecho solo de puntos) nombran carpetas, no archivos
        if (s.Length == 0 && input.Trim().Length > 0) s = "_";
        // CON, NUL, COM1... no se pueden usar, ni solos ni con extension ("NUL.txt")
        var stem = s.Split('.')[0];
        if (ReservedOnWindows.Contains(stem)) s = "_" + s;

        return new SafeFilename(s);
    }

    public string AsString => _value ?? string.Empty;
    public bool IsEmpty => string.IsNullOrEmpty(_value);

    public override string ToString() => AsString;

    public bool Equals(SafeFilename other) => string.Equals(AsString, other.AsString, StringComparison.Ordinal);
    public override bool Equals(object? obj) => obj is SafeFilename o && Equals(o);
    public override int GetHashCode() => AsString.GetHashCode(StringComparison.Ordinal);
    public static bool operator ==(SafeFilename a, SafeFilename b) => a.Equals(b);
    public static bool operator !=(SafeFilename a, SafeFilename b) => !a.Equals(b);
}
