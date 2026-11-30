using System.Text.RegularExpressions;

namespace PacCollector.Infrastructure.Plugins.Print;

// dispatcher de extraccion de un PrintLabelMapping sobre el texto del reporte.
// si el mapping tiene Pattern, evalua regex y extrae el grupo de captura indicado.
// si no, delega a la extraccion label-based "Label: value" (legacy).
//
// devuelve null cuando no hay match (no diferencia "missing" de "empty"; ambos
// son indistinguibles desde el punto de vista del consumidor).
internal static class LabelMappingExtractor
{
    public static string? Extract(PrintLabelMapping mapping, string text)
    {
        if (string.IsNullOrEmpty(mapping.Pattern))
            return ExtractByLabel(mapping.Label, text);

        return ExtractByRegex(mapping.Pattern!, mapping.Group, text);
    }

    private static string? ExtractByLabel(string label, string text)
    {
        if (string.IsNullOrEmpty(label)) return null;
        // solo espacios y tabulaciones alrededor del valor: un campo vacio no captura la linea siguiente
        var pat = $@"(?m)^[ \t]*{Regex.Escape(label)}[ \t]*:[ \t]*([^\r\n]+?)[ \t\r]*$";
        if (SpecRegex.Get(pat) is not { } re) return null;
        var m = SpecRegex.Match(re, text);
        if (!m.Success) return null;
        return TwoColumnFieldCollector.CleanValue(m.Groups[1].Value);
    }

    private static string? ExtractByRegex(string pattern, int groupIndex, string text)
    {
        // Multiline: las expresiones de una ficha suelen usar ^ y $ por linea. Una
        // expresion invalida no llega aca: la ficha se rechaza al cargarla.
        if (SpecRegex.Get(pattern, RegexOptions.Multiline) is not { } re) return null;
        var m = SpecRegex.Match(re, text);
        if (!m.Success) return null;
        if (groupIndex < 0 || groupIndex >= m.Groups.Count) return null;
        var v = m.Groups[groupIndex].Value;
        return TwoColumnFieldCollector.CleanValue(v);
    }
}
