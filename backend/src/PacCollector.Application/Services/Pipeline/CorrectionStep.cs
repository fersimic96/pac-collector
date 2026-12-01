using PacCollector.Domain.Corrections;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// PASO del camino de la muestra, entre "¿ya la tengo?" y "guardar": CORREGIR.
//
// Si el tipo de equipo tiene reglas de correccion activas, busca el punto de
// muestreo, calcula los valores corregidos y los deja anotados en la muestra. Si
// no puede hacerlo con seguridad, la muestra queda RETENIDA: se guarda y se le
// confirma al equipo, pero no se exporta hasta que alguien la revise.
//
// Si el tipo de equipo no tiene reglas, o estan apagadas, la muestra sale de aca
// igual que entro. Por eso, sin reglas cargadas, el programa se comporta como
// antes de que existiera este paso.
//
// Aca no se hace ninguna cuenta: el calculo esta en Domain (CorrectionEngine).
public sealed class CorrectionStep
{
    private readonly ICorrectionRuleStore? _rules;

    public CorrectionStep(ICorrectionRuleStore? rules) => _rules = rules;

    // assignedPoint: el punto de muestreo elegido a mano, si lo hay
    public Sample Apply(Sample sample, string? assignedPoint = null)
    {
        if (_rules?.Current(sample.AnalyzerType) is not { Enabled: true } rules)
            return sample with { Correction = null };
        return sample with { Correction = CorrectionEngine.Evaluate(sample, rules, assignedPoint) };
    }

    // Para una muestra que ya estaba guardada y se vuelve a armar desde su mensaje
    // original (reinterpretar, o completar un ensayo que habia llegado incompleto).
    //
    // La correccion que tenia NO se recalcula si los valores del equipo son los
    // mismos: cambiar un factor no cambia lo que ya se informo. Solo si algun valor
    // corregido cambio de origen se calcula de nuevo, respetando el punto de
    // muestreo que alguien haya asignado a mano.
    public Sample Carry(Sample stored, Sample rebuilt)
    {
        if (stored.Correction is not { } previous)
            return rebuilt with { Correction = null };   // era anterior a las reglas: queda como estaba

        var sameValues = previous.Applied.All(a =>
            rebuilt.Extra.TryGetValue(a.Analyte, out var text) && text == a.OriginalText);
        var samePointText = _rules?.Current(rebuilt.AnalyzerType) is not { } rules
                            || CorrectionEngine.SamplePointTextOf(rebuilt, rules) == previous.SamplePointText;
        if (sameValues && samePointText)
            return rebuilt with { Correction = previous };

        return Apply(rebuilt, previous.AssignedByHand ? previous.SamplePoint : null);
    }
}
