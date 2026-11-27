using System.Globalization;

namespace PacCollector.Domain.ValueObjects;

// Lee un numero tal como lo escribe un equipo.
//
// Los equipos mandan los decimales con punto ("142.7"), pero segun como este
// configurado el equipo pueden llegar con coma ("142,7"). Antes un valor con coma
// se descartaba (por red) o se cortaba en la coma (en informes impresos: "210,5"
// quedaba como 210).
public static class PacNumber
{
    // true si el texto es un numero; acepta punto o coma como separador decimal.
    // No acepta separadores de miles: "1,234.5" o "1.234,5" no son un numero aca,
    // porque no se puede saber cual de los dos signos es el decimal.
    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var t = text.Trim();
        var commas = t.Count(c => c == ',');
        var dots = t.Count(c => c == '.');
        if (commas + dots > 1) return false;
        if (commas == 1) t = t.Replace(',', '.');

        return double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value);
    }
}
