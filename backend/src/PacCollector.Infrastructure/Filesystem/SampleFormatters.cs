using System.Globalization;
using System.Text;
using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Filesystem;

// Convierte una muestra en el TEXTO de cada formato de salida. No escribe nada
// en el disco ni lee la configuracion: recibe la muestra y devuelve el texto.
// Por eso cada formato se puede probar solo, comparando el texto que devuelve.
internal static class SampleFormatters
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // formato lims clasico para destilacion: KEY{delim}VALUE{delim}{eol}
    internal static string LimsClassicText(Sample sample, string delimiter, string eol, bool showKey, bool _showUnit)
    {
        var sb = new StringBuilder();
        void Put(string k, string v)
        {
            // este formato no admite comillas: el separador y los saltos de linea se sacan del valor
            k = FieldGuard.Delimited(k, delimiter);
            v = FieldGuard.Delimited(v, delimiter);
            if (showKey) sb.Append(k).Append(delimiter).Append(v).Append(delimiter).Append(eol);
            else sb.Append(v).Append(delimiter).Append(eol);
        }
        Put("AnalyzerType", sample.AnalyzerType);
        Put("AnalyzerSerialNumber", sample.Serial.AsString);
        Put("SampleIdentifier", sample.SampleIdentifier);
        if (sample.Operator is not null) Put("OperatorId", sample.Operator);
        if (sample.Program is not null) Put("ProgramName", sample.Program);
        if (sample.Ibp is { } ibp) Put("IBP", FormatNumber(ibp));
        if (sample.Fbp is { } fbp) Put("FBP", FormatNumber(fbp));
        if (sample.Residue is { } r) Put("Residue", FormatNumber(r));
        if (sample.Recovery is { } rec) Put("Recovery", FormatNumber(rec));
        foreach (var p in sample.Curve.Points)
            Put($"Recovered_{(uint)p.PctRecovered:D4}", FormatNumber(p.TemperatureC));
        foreach (var (k, v) in sample.Extra)
            Put(k, v);
        return sb.ToString();
    }

    internal static string LegibleReport(Sample sample)
    {
        var sb = new StringBuilder();
        sb.Append("PAC Collector — Reporte legible\n");
        sb.Append($"Generado: {DateTimeOffset.UtcNow.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", Inv)}\n");
        sb.Append(new string('=', 70));
        sb.Append('\n');
        sb.Append("\n═ IDENTIFICACIÓN ═\n");
        sb.Append($"  Modelo: {FieldGuard.SingleLine(sample.AnalyzerType)}\n");
        sb.Append($"  Serie: {FieldGuard.SingleLine(sample.Serial.AsString)}\n");
        sb.Append($"  Muestra: {FieldGuard.SingleLine(sample.SampleIdentifier)}\n");
        if (sample.Operator is not null) sb.Append($"  Operador: {FieldGuard.SingleLine(sample.Operator)}\n");
        if (sample.Program is not null) sb.Append($"  Programa: {FieldGuard.SingleLine(sample.Program)}\n");
        sb.Append("\n═ TIEMPOS ═\n");
        if (sample.StartAt is { } st)
            sb.Append($"  Inicio: {st.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", Inv)}\n");
        if (sample.EndAt is { } et)
            sb.Append($"  Fin:    {et.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", Inv)}\n");
        sb.Append("\n═ RESULTADOS ═\n");
        if (sample.Ibp is { } ibp) sb.Append($"  IBP:      {FormatNumber(ibp)} °C\n");
        if (sample.Fbp is { } fbp) sb.Append($"  FBP:      {FormatNumber(fbp)} °C\n");
        if (sample.Residue is { } rr) sb.Append($"  Residue:  {FormatNumber(rr)} %\n");
        if (sample.Recovery is { } rec) sb.Append($"  Recovery: {FormatNumber(rec)} %\n");
        if (!sample.Curve.IsEmpty)
        {
            sb.Append($"\n═ CURVA DE DESTILACIÓN ({sample.Curve.Count} puntos) ═\n");
            sb.Append("  %Recuperado    Temperatura (°C)\n");
            sb.Append("  ────────────  ─────────────────\n");
            foreach (var p in sample.Curve.Points)
            {
                var pct = FormatNumber(p.PctRecovered).PadLeft(10);
                var temp = p.TemperatureC.ToString("F1", Inv).PadLeft(10);
                sb.Append($"  {pct}%   {temp}\n");
            }
        }
        // Los valores de este informe ya son los corregidos. Aca queda el rastro: que
        // mando el equipo, que quedo y con que regla. Es el unico archivo de salida
        // donde figura el valor original, y figura rotulado como tal.
        if (sample.Correction is { Applied.Count: > 0 } correction)
        {
            sb.Append("\n═ CORRECCIÓN ═\n");
            sb.Append($"  Punto de muestreo: {FieldGuard.SingleLine(correction.SamplePoint ?? string.Empty)}");
            sb.Append(correction.AssignedByHand ? " (asignado a mano)\n" : "\n");
            sb.Append($"  Versión de las reglas: {correction.RuleSetVersion}\n");
            foreach (var a in correction.Applied)
            {
                var rule = a.Intercept == 0m
                    ? $"× {a.Slope.ToString(Inv)}"
                    : $"× {a.Slope.ToString(Inv)} {(a.Intercept < 0m ? "-" : "+")} {Math.Abs(a.Intercept).ToString(Inv)}";
                sb.Append($"  {FieldGuard.SingleLine(a.Analyte)}: valor del equipo {FieldGuard.SingleLine(a.OriginalText)} {rule} = {a.CorrectedText}\n");
            }
        }
        return sb.ToString();
    }

    internal static string CurveCsv(Sample sample)
    {
        var sb = new StringBuilder();
        sb.Append($"AnalyzerSN,{FieldGuard.Csv(sample.Serial.AsString, ',')}\n");
        sb.Append($"SampleID,{FieldGuard.Csv(sample.SampleIdentifier, ',')}\n");
        sb.Append("%Recuperado,Temperatura (°C)\n");
        if (sample.Ibp is { } ibp) sb.Append($"0 (IBP),{FormatNumber(ibp)}\n");
        foreach (var p in sample.Curve.Points)
            sb.Append($"{FormatNumber(p.PctRecovered)},{FormatNumber(p.TemperatureC)}\n");
        if (sample.Fbp is { } fbp && sample.FbpVolume is { } fv)
            sb.Append($"{FormatNumber(fv)} (FBP),{FormatNumber(fbp)}\n");
        return sb.ToString();
    }

    // CSV de 2 columnas Key;Value con todos los campos del sample
    internal static string SampleAllCsv(Sample sample, string? alias)
    {
        var sb = new StringBuilder();
        sb.Append("Key;Value\r\n");
        void Put(string k, string v)
        {
            sb.Append(CsvEscape(k));
            sb.Append(';');
            sb.Append(CsvEscape(v));
            sb.Append("\r\n");
        }
        Put("Instrument", alias ?? sample.AnalyzerType);
        Put("AnalyzerType", sample.AnalyzerType);
        Put("AnalyzerSN", sample.Serial.AsString);
        Put("SampleId", sample.SampleIdentifier);
        if (sample.Operator is not null) Put("OperatorId", sample.Operator);
        if (sample.Program is not null) Put("ProgramName", sample.Program);
        if (sample.Ibp is { } ibp) Put("IBP", FormatNumber(ibp));
        if (sample.Fbp is { } fbp) Put("FBP", FormatNumber(fbp));
        if (sample.Residue is { } rr) Put("Residue", FormatNumber(rr));
        if (sample.Recovery is { } rec) Put("Recovery", FormatNumber(rec));
        if (sample.FbpVolume is { } fv) Put("FBPVolume", FormatNumber(fv));
        foreach (var p in sample.Curve.Points)
            Put($"Recovered_{(uint)p.PctRecovered:D4}", FormatNumber(p.TemperatureC));
        foreach (var (k, v) in sample.Extra)
            Put(k, v);
        Put("ReceivedAt", sample.ReceivedAt.ToString("o", Inv));
        if (sample.StartAt is { } st) Put("StartAt", st.ToString("o", Inv));
        if (sample.EndAt is { } et) Put("EndAt", et.ToString("o", Inv));
        if (sample.SourceIp is not null) Put("SourceIP", sample.SourceIp);
        return sb.ToString();
    }

    // formato txt estilo LIMS Ethernet para destilacion
    internal static string LimsEthernetTxt(Sample sample, string? alias)
    {
        const string nan = "NaN";
        static string OptF(double? v) => v.HasValue ? FormatNumber(v.Value) : nan;
        static string FmtDt(DateTimeOffset? t)
            => t.HasValue ? t.Value.ToString("yyyy-MM-ddTHH:mm:ss.000", Inv) : nan;

        // un valor del equipo no puede partir la linea
        static string One(string? v) => FieldGuard.SingleLine(v);
        string Extra(string key) => sample.Extra.TryGetValue(key, out var v) ? One(v) : nan;
        string ExtraOr(string key1, string key2, string fallback) =>
            sample.Extra.TryGetValue(key1, out var v1) ? One(v1)
            : sample.Extra.TryGetValue(key2, out var v2) ? One(v2)
            : fallback;

        var sb = new StringBuilder();
        void Ln(string s) { sb.Append(s); sb.Append("\r\n"); }
        void Blank() => sb.Append("\r\n");

        Ln("Status: C");
        Ln($"Instrument: {One(alias ?? sample.AnalyzerType)}");
        Ln($"Probe serial number: {One(sample.Serial.AsString)}");
        Blank();
        Ln($"Sample: {One(sample.SampleIdentifier)}");
        Ln("Description: ");
        Ln($"Start of distillation: {FmtDt(sample.StartAt)}");
        Ln($"End of distillation: {FmtDt(sample.EndAt)}");
        Ln($"Standard: {One(sample.Program ?? nan)}");
        Ln($"Group: {ExtraOr("Group", "group", "1")}");
        Ln("Temp. unit: C");
        Ln($"Product: {ExtraOr("Product", "product", "")}");
        Blank();
        Ln($"Percent recovery: {OptF(sample.Recovery)}");
        Ln($"Corr. recovery: {nan}");
        Ln($"Residue: {OptF(sample.Residue)}");
        Ln($"Barom. pressure: {ExtraOr("BaromPressure", "barom_pressure", nan)}");
        Ln($"Total recovery: {nan}");
        Ln($"Corr. total recovery: {nan}");
        Ln($"Observed loss: {nan}");
        Ln($"Corr. loss: {nan}");
        Ln($"Condenser temp.: {Extra("CondensorTemp")}");
        Ln($"Receiver temp.: {Extra("ReceiverTemp")}");
        Ln($"Ambient temp.: {nan}");
        Blank();
        Ln($"User(Instrument): {One(sample.Operator ?? "")}");
        Ln($"Heating mode: {nan}");
        Ln($"FBP detection mode: {nan}");
        Ln($"Final heating adjustment: {nan}");
        Ln($"Stop condition: {nan}");
        Ln($"Temp. stop: {nan}");
        Blank();
        Ln("Corrected");
        Ln("========= ");
        Ln($"IBP {OptF(sample.Ibp)}");
        foreach (var p in sample.Curve.Points)
        {
            var rounded = Math.Round(p.PctRecovered);
            var label = Math.Abs(p.PctRecovered - rounded) < 1e-9
                ? $"{(int)p.PctRecovered}%"
                : $"{FormatNumber(p.PctRecovered)}%";
            Ln($"{label} {FormatNumber(p.TemperatureC)}");
        }
        Ln($"FBP {OptF(sample.Fbp)}");
        Blank();
        return sb.ToString();
    }

    internal static string MasterRow(Sample sample)
    {
        static string Opt(double? v) => v.HasValue ? FormatNumber(v.Value) : "";
        // los textos que escribe una persona en el equipo: una coma adentro corria
        // las columnas ("Apellido, Nombre" dejaba la fila con una columna de mas).
        // master.csv se abre con una planilla de calculo: tampoco pueden ser formulas.
        static string Text(string? v) => FieldGuard.Csv(FieldGuard.NoFormula(v), ',');
        return string.Join(',',
            sample.ReceivedAt.ToString("o", Inv),
            Text(sample.Serial.AsString),
            Text(sample.AnalyzerType),
            Text(sample.SampleIdentifier),
            Text(sample.Operator),
            Text(sample.Program),
            sample.StartAt?.ToString("o", Inv) ?? "",
            sample.EndAt?.ToString("o", Inv) ?? "",
            Opt(sample.Ibp),
            Opt(sample.Fbp),
            Opt(sample.Residue),
            Opt(sample.Recovery),
            Opt(sample.FbpVolume)) + "\n";
    }

    // CSV separado por punto y coma (el de "todos los datos")
    internal static string CsvEscape(string s) => FieldGuard.Csv(s, ';');

    internal static string FormatNumber(double v)
    {
        // mismo comportamiento que rust f64::to_string: shortest round-trippable representation
        return v.ToString("R", Inv);
    }
}
