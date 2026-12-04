using System.Globalization;
using System.Text;
using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Filesystem;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Hotfolder;

// renderer del template hotfolder. Mini-engine de substitucion:
//   {Path[:format][|fallback1|...|literal]}
//   ?{Path}? (prefijo de linea, skip si Path es null/empty)
//   {Curve.ForEach: <row>}  -> N lineas
//   {Extra.ForEach: <row>}  -> N lineas
//   {Array.<lista>[n]}       -> una posicion de una lista de valores del equipo
//   {Array.ForEach.<lista>: <row>} -> una linea por cada valor con dato de la lista
//
// Un valor del equipo se puede escribir dividido y con decimales fijos poniendo
// "/divisor" al final del formato: {Extra.CommonResultData.lRecovery:F1/1000}
// escribe 96.6 cuando el equipo mando 96600.
//
// No es un templating completo (no condicionales generales, no expresiones,
// no aritmetica mas alla de esa division). Es deliberadamente acotado para que el
// integrador escriba templates predecibles sin que el motor se vuelva un DSL
// turing-completo.
public static class HotfolderTemplateRenderer
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record RenderResult(string Filename, string Body);

    // true si la plantilla sirve para esta muestra: no declara condicion ("onlyIf"), o la
    // condicion da algun texto. Ejemplo: "{Extra.CommonResultData.chSerialNumber}" solo da
    // texto en las muestras que el OptiDist entrego por consulta, no en su informe impreso.
    public static bool Applies(HotfolderTemplate template, Sample sample, string? alias)
    {
        if (string.IsNullOrWhiteSpace(template.OnlyIf)) return true;
        var value = SubstituteTokens(template.OnlyIf, new RenderContext(sample, alias, static v => v));
        return !string.IsNullOrWhiteSpace(value);
    }

    public static RenderResult Render(HotfolderTemplate template, Sample sample, string? alias)
    {
        // En el nombre del archivo, a cada valor del equipo se le cambian por "_" los
        // caracteres que no pueden ir en un nombre: una muestra "TK 110/20" no abre una
        // carpeta ni pierde lo que esta antes de la barra. El nombre completo lo termina
        // de limpiar quien lo escribe.
        var filename = SubstituteTokens(template.FilenameTemplate, new RenderContext(sample, alias, SafeFilename.ReplaceForbiddenChars));
        var ctx = new RenderContext(sample, alias, EscaperFor(template));
        var eol = string.Equals(template.LineEnding, "CRLF", StringComparison.OrdinalIgnoreCase) ? "\r\n" : "\n";

        var sb = new StringBuilder();
        foreach (var line in template.Lines)
        {
            var rendered = RenderLine(line, ctx, eol);
            if (rendered is null) continue;  // condicional fallida
            if (template.TrimEmptyLines && rendered.Length == 0) continue;
            sb.Append(rendered);
            // si rendered ya termina con eol (ForEach), no agregar otro
            if (!rendered.EndsWith(eol, StringComparison.Ordinal))
                sb.Append(eol);
        }
        return new RenderResult(filename, sb.ToString());
    }

    // como se protege cada valor del equipo, segun lo que declara la plantilla
    private static Func<string, string> EscaperFor(HotfolderTemplate template)
    {
        switch ((template.ValueEscaping ?? "line").ToLowerInvariant())
        {
            case "none":
                return static v => v;
            case "csv":
                var delimiter = string.IsNullOrEmpty(template.CsvDelimiter) ? ';' : template.CsvDelimiter[0];
                return v => FieldGuard.Csv(v, delimiter);
            default:
                return static v => FieldGuard.SingleLine(v);
        }
    }

    // devuelve null cuando el prefijo condicional falla (skip de linea)
    private static string? RenderLine(string line, RenderContext ctx, string eol)
    {
        // prefijo condicional ?{Path}? — substituye tokens internos y skip si vacio
        if (line.StartsWith('?'))
        {
            var endQuestion = line.IndexOf('?', 1);
            if (endQuestion > 1)
            {
                var condExpr = line[1..endQuestion];   // ej. "{Operator}" con braces
                var rest = line[(endQuestion + 1)..];
                var condValue = SubstituteTokens(condExpr, ctx);
                if (string.IsNullOrEmpty(condValue)) return null;
                line = rest;
            }
        }

        // ForEach (cubre toda la linea — el row-template puede ser cualquier cosa)
        if (TryExpandArrayForEach(line, ctx, eol, out var arrayRows)) return arrayRows;
        var foreachResult = TryExpandForEach(line, ctx, eol);
        if (foreachResult is not null) return foreachResult;

        return SubstituteTokens(line, ctx);
    }

    // detecta la linea {Array.ForEach.<lista>: <row>}: una linea por cada valor con dato
    // de esa lista, en orden. Dentro del row estan {Value} (con formato) e {Index}.
    // Si la lista no existe o no tiene ningun valor, no se escribe NINGUNA linea
    // (rows queda en null), ni siquiera una vacia.
    private static bool TryExpandArrayForEach(string line, RenderContext ctx, string eol, out string? rows)
    {
        rows = null;
        const string prefix = "{Array.ForEach.";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith('}')) return false;
        var colon = line.IndexOf(':', prefix.Length);
        if (colon < 0) return false;

        var name = line[prefix.Length..colon].Trim();
        var rowTemplate = line[(colon + 1)..^1];
        if (!ctx.Arrays.TryGetValue(name, out var values)) return true;

        var sb = new StringBuilder();
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] is not { } value) continue;
            sb.Append(SubstituteTokens(rowTemplate, ctx.WithArrayEntry(i, value)));
            sb.Append(eol);
        }
        if (sb.Length > 0) rows = sb.ToString();
        return true;
    }

    // detecta lineas {Curve.ForEach: <row>} o {Extra.ForEach: <row>}
    // (la linea entera tiene que ser el ForEach — no se mezclan con otros tokens)
    private static string? TryExpandForEach(string line, RenderContext ctx, string eol)
    {
        const string curvePrefix = "{Curve.ForEach:";
        const string extraPrefix = "{Extra.ForEach:";
        if (line.StartsWith(curvePrefix, StringComparison.Ordinal) && line.EndsWith('}'))
        {
            var rowTemplate = line[curvePrefix.Length..^1];
            var sb = new StringBuilder();
            foreach (var p in ctx.Sample.Curve.Points)
            {
                var pointCtx = ctx.WithCurvePoint(p);
                sb.Append(SubstituteTokens(rowTemplate, pointCtx));
                sb.Append(eol);
            }
            return sb.ToString();
        }
        if (line.StartsWith(extraPrefix, StringComparison.Ordinal) && line.EndsWith('}'))
        {
            var rowTemplate = line[extraPrefix.Length..^1];
            var sb = new StringBuilder();
            foreach (var kv in ctx.Sample.Extra)
            {
                if (kv.Key == "hpgl_curve") continue;  // bloque HP-GL crudo se excluye de outputs
                var extraCtx = ctx.WithExtraEntry(kv.Key, kv.Value);
                sb.Append(SubstituteTokens(rowTemplate, extraCtx));
                sb.Append(eol);
            }
            return sb.ToString();
        }
        return null;
    }

    private static string SubstituteTokens(string template, RenderContext ctx)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < template.Length)
        {
            var open = template.IndexOf('{', i);
            if (open < 0) { sb.Append(template, i, template.Length - i); break; }
            sb.Append(template, i, open - i);
            var close = FindMatchingClose(template, open);
            if (close < 0) { sb.Append(template, open, template.Length - open); break; }
            var expr = template[(open + 1)..close];
            sb.Append(ctx.Escape(ResolveExpression(expr, ctx) ?? ""));
            i = close + 1;
        }
        return sb.ToString();
    }

    // matching de { } simple — no se anida porque ForEach se procesa en otro path
    private static int FindMatchingClose(string s, int open)
    {
        for (var i = open + 1; i < s.Length; i++)
        {
            if (s[i] == '}') return i;
        }
        return -1;
    }

    // expr: Path[:format][|fallback|fallback|...|literal]
    // Cuando hay multiples segmentos (separados por |), el ULTIMO que no resuelve se
    // trata como literal — eso permite {StartAt:yyyy-MM-dd|NaN} -> "NaN" si StartAt null.
    // Cuando hay UN solo segmento y no resuelve, devuelve null — para no devolver
    // accidentalmente el nombre del path como "literal" (ej. {Operator} -> null, no "Operator").
    private static string? ResolveExpression(string expr, RenderContext ctx)
    {
        var parts = expr.Split('|');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            var colon = part.IndexOf(':');
            var path = colon >= 0 ? part[..colon] : part;
            var format = colon >= 0 ? part[(colon + 1)..] : null;

            var resolved = ResolvePath(path.Trim(), format, ctx);
            if (resolved is not null) return resolved;
            // ultima parte de un fallback chain explicito (>=2 segmentos): tratar como literal
            if (i == parts.Length - 1 && parts.Length > 1) return part;
        }
        return null;
    }

    private static string? ResolvePath(string path, string? format, RenderContext ctx)
    {
        if (path.StartsWith("Extra.", StringComparison.Ordinal))
        {
            var key = path["Extra.".Length..];
            if (!ctx.Sample.Extra.TryGetValue(key, out var v) || string.IsNullOrEmpty(v)) return null;
            // sin formato, o si el valor no es un numero: se escribe tal como lo mando el equipo
            if (format is null || !PacNumber.TryParse(v, out var number)) return v;
            return FormatInstrumentNumber(number, format);
        }

        // una posicion de una lista de valores: Array.DistData.alVapTempCorrected_bin[5]
        if (path.StartsWith("Array.", StringComparison.Ordinal))
        {
            var open = path.LastIndexOf('[');
            if (open < 0 || !path.EndsWith(']')) return null;
            if (!int.TryParse(path[(open + 1)..^1], NumberStyles.None, Inv, out var index)) return null;
            var name = path["Array.".Length..open];
            if (!ctx.Arrays.TryGetValue(name, out var values) || index >= values.Count) return null;
            return values[index] is { } value ? FormatInstrumentNumber(value, format) : null;
        }

        // contexto especial de Array.ForEach
        if (ctx.ArrayEntry is var (aindex, avalue))
        {
            switch (path)
            {
                case "Value": return FormatInstrumentNumber(avalue, format);
                case "Index": return aindex.ToString(Inv);
            }
        }

        // contexto especial de Curve.ForEach
        if (ctx.CurvePoint is { } cp)
        {
            switch (path)
            {
                case "PctRecovered": return FormatDouble(cp.PctRecovered, format);
                case "PctLabel":
                    var rounded = Math.Round(cp.PctRecovered);
                    return Math.Abs(cp.PctRecovered - rounded) < 1e-9
                        ? $"{(int)cp.PctRecovered}%"
                        : $"{FormatDouble(cp.PctRecovered, format)}%";
                case "PctPadded4":
                    return ((uint)cp.PctRecovered).ToString("D4", Inv);
                case "TemperatureC": return FormatDouble(cp.TemperatureC, format);
            }
        }

        // contexto especial de Extra.ForEach
        if (ctx.ExtraEntry is var (ekey, eval))
        {
            switch (path)
            {
                case "Key": return ekey;
                case "Value": return eval;
            }
        }

        // contexto normal: campos del Sample
        var s = ctx.Sample;
        return path switch
        {
            "Serial" => s.Serial.AsString,
            "AnalyzerType" => s.AnalyzerType,
            "SampleIdentifier" => string.IsNullOrEmpty(s.SampleIdentifier) ? null : s.SampleIdentifier,
            "Operator" => string.IsNullOrEmpty(s.Operator) ? null : s.Operator,
            "Program" => string.IsNullOrEmpty(s.Program) ? null : s.Program,
            "Alias" => string.IsNullOrEmpty(ctx.Alias) ? null : ctx.Alias,
            "Ibp" => FormatNullableDouble(s.Ibp, format),
            "Fbp" => FormatNullableDouble(s.Fbp, format),
            "Residue" => FormatNullableDouble(s.Residue, format),
            "Recovery" => FormatNullableDouble(s.Recovery, format),
            "FbpVolume" => FormatNullableDouble(s.FbpVolume, format),
            "EndOfTest" => s.EndOfTest?.ToString().ToLowerInvariant(),
            "StartAt" => FormatNullableDate(s.StartAt, format),
            "EndAt" => FormatNullableDate(s.EndAt, format),
            "ReceivedAt" => FormatDate(s.ReceivedAt, format),
            "SourceIp" => string.IsNullOrEmpty(s.SourceIp) ? null : s.SourceIp,
            _ => null,
        };
    }

    private static string? FormatNullableDouble(double? v, string? format)
        => v.HasValue ? FormatDouble(v.Value, format) : null;

    private static string FormatDouble(double v, string? format)
        => format is null ? v.ToString("R", Inv) : v.ToString(format, Inv);

    // Escribe un numero que mando el equipo. El formato puede terminar en "/divisor":
    // "F1/1000" divide por 1000 y deja un decimal (96600 -> 96.6); "F0/60" pasa segundos
    // a minutos (300 -> 5). Devuelve null cuando el equipo marco "sin dato" (por ejemplo
    // -2147483648), para que la plantilla ponga su texto de reemplazo: {...:F1/1000|NaN}.
    //
    // La cuenta se hace en decimal, no en binario, para redondear como IRIS: 34450
    // milesimas son 34,45 y con un decimal se escribe 34.5. En binario 34,45 queda
    // apenas por debajo y saldria 34.4.
    private static string? FormatInstrumentNumber(double raw, string? format)
    {
        if (!double.IsFinite(raw) || OptiDistProtocol.IsSentinel(raw)) return null;

        var numberFormat = format;
        var divisor = 1.0;
        var slash = format?.LastIndexOf('/') ?? -1;
        if (slash >= 0)
        {
            if (!double.TryParse(format![(slash + 1)..], NumberStyles.Float, Inv, out divisor) || divisor <= 0)
                return null;
            numberFormat = format[..slash];
        }
        if (string.IsNullOrEmpty(numberFormat)) numberFormat = null;

        string text;
        try
        {
            var value = (decimal)raw / (decimal)divisor;
            text = numberFormat is null ? value.ToString(Inv) : value.ToString(numberFormat, Inv);
        }
        catch (Exception e) when (e is OverflowException or FormatException)
        {
            // un numero fuera del rango de decimal, o un formato que decimal no acepta ("R")
            text = FormatDouble(raw / divisor, numberFormat);
        }

        // -0,04 con un decimal quedaria "-0.0": se escribe "0.0"
        if (text.StartsWith('-') && double.TryParse(text, NumberStyles.Float, Inv, out var written) && written == 0)
            text = text[1..];
        return text;
    }

    private static string? FormatNullableDate(DateTimeOffset? v, string? format)
        => v.HasValue ? FormatDate(v.Value, format) : null;

    private static string FormatDate(DateTimeOffset v, string? format)
        => format is null ? v.ToString("o", Inv) : v.ToString(format, Inv);

    // contexto de render: sample + alias + opcional punto de curva / entrada de extra /
    // posicion de una lista de valores
    private sealed class RenderContext
    {
        // las listas de valores del equipo se leen del mensaje original, una sola vez y
        // solo si la plantilla pide alguna
        private readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<double?>>> _arrays;

        public Sample Sample { get; }
        public string? Alias { get; }
        public CurvePoint? CurvePoint { get; }
        public (string Key, string Value)? ExtraEntry { get; }
        public (int Index, double Value)? ArrayEntry { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<double?>> Arrays => _arrays.Value;
        // protege un valor antes de ponerlo en la linea
        public Func<string, string> Escape { get; }

        public RenderContext(Sample sample, string? alias, Func<string, string> escape)
            : this(sample, alias, escape, new(() => SampleArrays.Of(sample)), null, null, null)
        {
        }

        private RenderContext(
            Sample sample,
            string? alias,
            Func<string, string> escape,
            Lazy<IReadOnlyDictionary<string, IReadOnlyList<double?>>> arrays,
            CurvePoint? cp,
            (string, string)? extra,
            (int, double)? arrayEntry)
        {
            Sample = sample;
            Alias = alias;
            Escape = escape;
            _arrays = arrays;
            CurvePoint = cp;
            ExtraEntry = extra;
            ArrayEntry = arrayEntry;
        }

        public RenderContext WithCurvePoint(CurvePoint cp) => new(Sample, Alias, Escape, _arrays, cp, null, null);
        public RenderContext WithExtraEntry(string key, string value) => new(Sample, Alias, Escape, _arrays, null, (key, value), null);
        public RenderContext WithArrayEntry(int index, double value) => new(Sample, Alias, Escape, _arrays, null, null, (index, value));
    }
}
