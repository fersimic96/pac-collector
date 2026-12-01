using System.Globalization;
using PacCollector.Domain.Entities;

namespace PacCollector.Domain.Corrections;

// APLICA LAS REGLAS DE CORRECCION A UNA MUESTRA. No guarda ni exporta nada: recibe
// la muestra y las reglas, y devuelve que hay que hacer con ella.
//
// Tres cosas que no se negocian:
//   - El valor que mando el equipo no se toca. El corregido va aparte.
//   - Todo calculo parte del valor ORIGINAL. Por eso corregir dos veces la misma
//     muestra da el mismo resultado, y no "corregido del corregido".
//   - Ante la duda, se retiene. Una muestra cuyo punto de muestreo no se reconoce
//     con seguridad no sale: es preferible que alguien la mire a mandar un valor
//     sin corregir, que es justo lo que este mecanismo viene a evitar.
//
// Las cuentas se hacen en decimal, no en punto flotante: 89,0 × 1,01 tiene que
// dar 89,89 y no 89,89000000000001.
public static class CorrectionEngine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // assignedPoint: el punto de muestreo que alguien eligio a mano desde la pantalla
    // para una muestra retenida. Si viene, no se lo busca en el texto.
    public static SampleCorrection Evaluate(Sample sample, CorrectionRuleSet rules, string? assignedPoint = null)
    {
        var pointText = SamplePointTextOf(sample, rules);

        if (rules.IgnoreSampleIds.Any(id => string.Equals(id.Trim(), sample.SampleIdentifier.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return new SampleCorrection
            {
                Status = CorrectionStatus.Excluded,
                SamplePointText = pointText,
                RuleSetVersion = rules.Version,
                Reason = $"\"{sample.SampleIdentifier}\" figura como mensaje de prueba: no es un ensayo",
            };
        }

        string pointId;
        if (assignedPoint is not null)
        {
            var known = rules.Points.FirstOrDefault(p => string.Equals(p.Id, assignedPoint, StringComparison.OrdinalIgnoreCase));
            if (known is null)
                return Hold(rules, pointText, $"el punto de muestreo asignado, \"{assignedPoint}\", no existe en las reglas", byHand: true);
            pointId = known.Id;
        }
        else
        {
            var match = SamplePointMatcher.Match(pointText, rules.Points);
            if (match.IsAmbiguous)
                return Hold(rules, pointText,
                    $"\"{pointText}\" coincide con más de un punto de muestreo: {string.Join(", ", match.PointIds)}");
            if (!match.IsUnique)
                return Hold(rules, pointText,
                    string.IsNullOrWhiteSpace(pointText)
                        ? "la muestra no trae punto de muestreo"
                        : $"no se reconoce el punto de muestreo en \"{pointText}\"");
            pointId = match.PointId!;
        }

        var applied = new List<AppliedCorrection>();
        var withoutRule = new List<string>();
        var unreadable = new List<string>();

        foreach (var (analyte, text) in sample.Extra)
        {
            var rule = rules.RuleFor(analyte, pointId);
            if (string.IsNullOrWhiteSpace(text)) continue;        // el equipo no mando valor: no hay nada que corregir

            if (rule is null)
            {
                // solo cuentan los que son resultados (numeros); el nombre del equipo o un texto no llevan regla
                if (TryParse(text, out _) && IsAnalyteOfTheRules(rules, analyte)) withoutRule.Add(analyte);
                continue;
            }
            if (!TryParse(text, out var original))
            {
                unreadable.Add($"{analyte} (\"{text}\")");
                continue;
            }

            var decimals = rule.Decimals ?? DecimalsOf(text);
            var corrected = Math.Round(original * rule.Slope + rule.Intercept, decimals, MidpointRounding.AwayFromZero);
            applied.Add(new AppliedCorrection(
                Analyte: analyte,
                OriginalText: text,
                Original: original,
                Corrected: corrected,
                CorrectedText: corrected.ToString("F" + decimals, Inv),
                Slope: rule.Slope,
                Intercept: rule.Intercept,
                Decimals: decimals));
        }

        if (unreadable.Count > 0)
            return Hold(rules, pointText,
                $"no se pudo leer como número el valor de {string.Join(", ", unreadable)}, que lleva corrección",
                pointId, assignedPoint is not null);

        if (withoutRule.Count > 0 && rules.WhenAnalyteHasNoRule == MissingRulePolicy.Hold)
            return Hold(rules, pointText,
                $"para el punto {pointId} no hay regla de {string.Join(", ", withoutRule)}",
                pointId, assignedPoint is not null);

        return new SampleCorrection
        {
            Status = CorrectionStatus.Corrected,
            SamplePoint = pointId,
            SamplePointText = pointText,
            AssignedByHand = assignedPoint is not null,
            RuleSetVersion = rules.Version,
            Applied = applied,
        };
    }

    // el texto de la muestra donde se busca el punto de muestreo
    public static string SamplePointTextOf(Sample sample, CorrectionRuleSet rules)
    {
        if (string.Equals(rules.SamplePointField, CorrectionRuleSet.SampleIdentifierField, StringComparison.OrdinalIgnoreCase))
            return sample.SampleIdentifier;
        return sample.Extra.TryGetValue(rules.SamplePointField, out var value) ? value : string.Empty;
    }

    // Un analito "es de las reglas" si alguna regla lo nombra, para cualquier punto.
    // Los que ninguna regla nombra (la densidad, si no se corrige en ningun punto)
    // no hacen retener la muestra: no llevan correccion.
    private static bool IsAnalyteOfTheRules(CorrectionRuleSet rules, string analyte)
        => rules.Rules.Any(r => string.Equals(r.Analyte, analyte, StringComparison.Ordinal));

    private static SampleCorrection Hold(
        CorrectionRuleSet rules, string? pointText, string reason, string? pointId = null, bool byHand = false)
        => new()
        {
            Status = CorrectionStatus.Held,
            SamplePoint = pointId,
            SamplePointText = pointText,
            AssignedByHand = byHand,
            RuleSetVersion = rules.Version,
            Reason = reason,
        };

    // lee un valor del equipo como decimal. Acepta coma decimal ("89,0").
    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var clean = text.Trim();
        if (clean.Contains(',') && !clean.Contains('.')) clean = clean.Replace(',', '.');
        return decimal.TryParse(clean, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out value);
    }

    // cuantos decimales traia el valor del equipo: "89.0" -> 1, "0,04" -> 2, "261" -> 0
    public static int DecimalsOf(string text)
    {
        var clean = text.Trim();
        var separator = clean.LastIndexOfAny(['.', ',']);
        return separator < 0 ? 0 : Math.Min(10, clean.Length - separator - 1);
    }
}
