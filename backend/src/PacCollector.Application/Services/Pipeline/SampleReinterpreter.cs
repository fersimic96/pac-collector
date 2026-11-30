using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// en que termino volver a interpretar una muestra guardada
public enum ReinterpretOutcome
{
    Unchanged,  // se interpreto y dio lo mismo que ya estaba guardado
    Updated,    // algun dato cambio y la muestra se actualizo
    Skipped,    // no se pudo interpretar; la muestra queda como estaba
}

public sealed record ReinterpretResult(
    ReinterpretOutcome Outcome,
    string? Reason = null,
    string? OldSerial = null,
    string? NewSerial = null,
    string? SampleIdentifier = null,
    string? SourceIp = null,
    string? AnalyzerType = null,
    RawMessageChannel Channel = RawMessageChannel.Lims,
    // true si, con los datos corregidos, quedo igual a otra muestra ya guardada
    bool RepeatedRun = false)
{
    public static ReinterpretResult Skip(string reason) => new(ReinterpretOutcome.Skipped, Reason: reason);
}

// Vuelve a interpretar el mensaje original de una muestra ya guardada, con los
// plugins de ahora, y actualiza la muestra si algo cambia. Sirve cuando se
// corrige como se lee un dato (la hora, el numero de serie): las muestras
// viejas quedaron con el dato mal y el mensaje original sigue guardado.
//
// Solo cambia la muestra en la base. No vuelve a escribir los archivos de
// exportacion (el LIMS recibiria el mismo ensayo dos veces) ni borra nada.
// Si no se puede interpretar, la muestra queda como estaba.
public sealed class SampleReinterpreter
{
    private readonly MessageInterpretation _interpretation;
    private readonly ISampleRepository _samples;
    private readonly IRawMessageStore _rawMessages;
    private readonly CorrectionStep _correction;

    public SampleReinterpreter(
        MessageInterpretation interpretation, ISampleRepository samples, IRawMessageStore rawMessages,
        CorrectionStep? correction = null)
    {
        _interpretation = interpretation;
        _samples = samples;
        _rawMessages = rawMessages;
        _correction = correction ?? new CorrectionStep(null);
    }

    public async Task<ReinterpretResult> ReinterpretAsync(RawMessage message, CancellationToken ct = default)
    {
        if (message.SampleUuid is not { Length: > 0 } uuid)
            return ReinterpretResult.Skip("el mensaje no dio origen a una muestra");
        var stored = await _samples.FindByUuidAsync(uuid, ct);
        if (stored is null)
            return ReinterpretResult.Skip("la muestra ya no está guardada");
        if (await _rawMessages.GetBytesAsync(message.Id, ct) is not { } raw)
            return ReinterpretResult.Skip("no está el mensaje original");

        // una muestra completada por otro camino tiene dos mensajes: vale el que la armo
        var contentHash = SampleFinisher.HashOf(raw.Span);
        if (!string.Equals(contentHash, stored.ContentHash, StringComparison.OrdinalIgnoreCase))
            return ReinterpretResult.Skip("la muestra se armó con otro mensaje");

        // se interpreta con los datos de recepcion de la muestra guardada; para un resultado
        // pedido a un equipo, el tipo es el que ya tenia la muestra
        var interpreted = _interpretation.Interpret(message.Channel, raw, stored.AnalyzerType, stored.SourceIp, stored.ReceivedAt);
        if (interpreted.Failure is { } failure)
            return ReinterpretResult.Skip($"el plugin no pudo interpretarlo: {failure.Message}");
        if (interpreted.Sample is not { } parsed)
            return ReinterpretResult.Skip("no hay un plugin activo que lo interprete");
        if (parsed.Validate() is { Count: > 0 } problems)
            return ReinterpretResult.Skip("la muestra interpretada no es válida: " + string.Join("; ", problems));

        var updated = SampleFinisher.Finish(parsed with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt }, contentHash);
        // la correccion que tenia la muestra la acompana; solo se recalcula si cambio un valor de origen
        updated = _correction.Carry(stored, updated);
        if (SameData(stored, updated))
            return new ReinterpretResult(ReinterpretOutcome.Unchanged);

        await _samples.ReplaceAsync(updated, ct);

        // ¿quedo igual a otra muestra guardada? Es el mismo ensayo recibido por dos caminos
        var twin = updated.StartAt is { } start
            ? await _samples.FindForRunAsync(updated.Serial.AsString, updated.SampleIdentifier, start, updated.Uuid, ct)
            : null;
        return new ReinterpretResult(
            ReinterpretOutcome.Updated,
            OldSerial: stored.Serial.AsString,
            NewSerial: updated.Serial.AsString,
            SampleIdentifier: updated.SampleIdentifier,
            SourceIp: updated.SourceIp,
            AnalyzerType: updated.AnalyzerType,
            Channel: message.Channel,
            RepeatedRun: twin is not null);
    }

    // compara los datos de dos muestras, sin mirar la uuid ni el mensaje original
    private static bool SameData(Sample a, Sample b)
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
           && a.Warnings.SequenceEqual(b.Warnings)
           && ReferenceEquals(a.Correction, b.Correction);
}
