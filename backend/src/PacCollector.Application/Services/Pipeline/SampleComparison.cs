using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Services;

// Comparar dos versiones del mismo ensayo, y anotar cuando el equipo lo volvio a
// mandar con datos distintos. Lo usan el paso de repetidas (DuplicateCheck), la
// receta (SampleProcessingService) y la reinterpretacion (SampleReinterpreter).
public static class SampleComparison
{
    // asi empieza el aviso que se le deja a una muestra actualizada por un reenvio
    public const string ResentNotePrefix = "El equipo volvió a mandar este ensayo con datos distintos";

    // Compara los DATOS de dos muestras: lo que mando el equipo. No mira quien es cada
    // una (uuid), cuando se recibio, por donde llego ni el mensaje original.
    public static bool SameData(Sample a, Sample b)
        => a.Serial.AsString == b.Serial.AsString
           && a.AnalyzerType == b.AnalyzerType
           && a.SampleIdentifier == b.SampleIdentifier
           && a.Operator == b.Operator
           && a.Program == b.Program
           && a.StartAt == b.StartAt
           && a.EndAt == b.EndAt
           && a.EndOfTest == b.EndOfTest
           && a.AlarmBitmask == b.AlarmBitmask
           && a.IsDistillation == b.IsDistillation
           && a.Ibp == b.Ibp
           && a.Fbp == b.Fbp
           && a.Residue == b.Residue
           && a.Recovery == b.Recovery
           && a.FbpVolume == b.FbpVolume
           && a.Curve.Points.SequenceEqual(b.Curve.Points)
           && a.Extra.SequenceEqual(b.Extra)
           && a.Units.SequenceEqual(b.Units)
           && WithoutResentNote(a.Warnings).SequenceEqual(WithoutResentNote(b.Warnings));

    // Deja en la muestra el aviso de que el equipo la reenvio con datos distintos. Hay
    // uno solo: si ya tenia uno de un reenvio anterior, se reemplaza.
    public static Sample WithResentNote(Sample sample, DateTimeOffset when)
    {
        var local = TimeZoneInfo.ConvertTime(when, InstrumentClock.Zone);
        var warnings = WithoutResentNote(sample.Warnings).ToList();
        warnings.Add($"{ResentNotePrefix} el {local:dd/MM/yyyy} a las {local:HH:mm}: se actualizó lo guardado. " +
                     "No se volvió a exportar: lo que ya se había exportado puede tener los datos anteriores.");
        return sample with { Warnings = warnings };
    }

    private static IEnumerable<string> WithoutResentNote(IEnumerable<string> warnings)
        => warnings.Where(w => !w.StartsWith(ResentNotePrefix, StringComparison.Ordinal));

    // por que camino llego un mensaje, como texto para guardar en la muestra
    public static string ChannelName(RawMessageChannel channel) => channel switch
    {
        RawMessageChannel.Print => "print",
        RawMessageChannel.Poll => "poll",
        _ => "lims",
    };

    // ¿"incoming" llego por el mismo camino que la muestra guardada?
    //
    // Una muestra guardada antes de que se anotara el camino no lo dice. Ahi solo se
    // sabe con certeza un caso: lo que se guardo en XML llego por consulta. En los
    // demas casos no se sabe, y se contesta que no.
    public static bool SamePath(Sample stored, Sample incoming)
    {
        if (incoming.Channel.Length == 0) return false;
        if (stored.Channel.Length > 0) return stored.Channel == incoming.Channel;
        return stored.RawFormat == "xml" && incoming.Channel == "poll";
    }
}
