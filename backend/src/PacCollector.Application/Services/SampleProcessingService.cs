using System.Runtime.ExceptionServices;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// EL CAMINO que sigue cada mensaje que llega de un equipo, por red, por impresion
// o por consulta. Este archivo es "la receta": dice en que orden se hacen las
// cosas y que pasa si una falla. Cada paso esta en su propio archivo, en la
// carpeta Pipeline, y se puede leer y probar por separado.
//
// Orden, siempre el mismo:
//   1) guardar el mensaje original tal como llego        -> RawMessageJournal
//   2) buscar quien lo sabe interpretar (el plugin)      -> MessageInterpretation
//   3) interpretarlo: sale una muestra                   -> MessageInterpretation, SampleFinisher
//   4) anotar el equipo en el catalogo                   -> InstrumentCatalogStep
//   5) ver si la muestra ya estaba guardada (repetida)   -> DuplicateCheck
//      (si el equipo la reenvio con datos distintos, se actualiza y no se exporta de nuevo)
//   5b) corregir los valores, si el tipo de equipo tiene reglas -> CorrectionStep
//   6) guardar la muestra en la base                     -> recien aca se le confirma al equipo
//   7) escribir los archivos de exportacion              -> SampleExporter
//      (una muestra retenida por la correccion se guarda, pero no se exporta)
//   8) avisar a la pantalla
//
// PARA AGREGAR UN PASO NUEVO (por ejemplo, corregir un valor antes de guardar): se
// escribe una clase en Pipeline y se la llama desde ProcessAsync, en el lugar del
// orden que le toca. Los demas pasos no se tocan.
//
// Que se le responde al equipo (lo decide quien llama, segun como termina esto):
//   - devuelve true o false sin error -> "recibido". El mensaje esta guardado.
//   - lanza una excepcion             -> "rechazado". O no se pudo guardar el
//     mensaje, o el plugin no lo pudo interpretar, o no se pudo guardar la muestra.
//
// Si falla el paso 7, la muestra ya esta guardada: se anota que la exportacion
// quedo pendiente y se reintenta despues. No se rechaza al equipo por eso.
public sealed class SampleProcessingService
{
    private readonly ISampleRepository _samples;
    private readonly IEventBus _events;
    private readonly TimeProvider _time;

    // los pasos
    private readonly RawMessageJournal _journal;
    private readonly MessageInterpretation _interpretation;
    private readonly InstrumentCatalogStep _catalog;
    private readonly DuplicateCheck _duplicates;
    private readonly CorrectionStep _correction;
    private readonly SampleExporter _exporter;
    private readonly SampleReinterpreter _reinterpreter;

    public SampleProcessingService(
        IPluginRegistry plugins,
        ISampleRepository samples,
        IInstrumentRepository instruments,
        IRawMessageStore rawMessages,
        IFileWriter files,
        IEventBus events,
        TimeProvider time,
        IHostInfo? host = null,
        ICorrectionRuleStore? corrections = null)
    {
        _samples = samples;
        _events = events;
        _time = time;

        _journal = new RawMessageJournal(rawMessages, files, events);
        _interpretation = new MessageInterpretation(plugins);
        _catalog = new InstrumentCatalogStep(instruments, events, host);
        _duplicates = new DuplicateCheck(samples);
        _correction = new CorrectionStep(corrections);
        _exporter = new SampleExporter(files, samples, events);
        _reinterpreter = new SampleReinterpreter(_interpretation, samples, rawMessages, _correction);
    }

    public Task<bool> ProcessRawMessageAsync(ReadOnlyMemory<byte> raw, string? sourceIp, CancellationToken ct = default)
        => ProcessAsync(RawMessageChannel.Lims, raw, sourceIp, ct);

    public Task<bool> ProcessPrintMessageAsync(ReadOnlyMemory<byte> raw, string? sourceIp, CancellationToken ct = default)
        => ProcessAsync(RawMessageChannel.Print, raw, sourceIp, ct);

    // un resultado que entrego un equipo al que se le pregunto. El tipo de equipo
    // no viene en el mensaje: lo sabe el conector por el catalogo.
    public Task<bool> ProcessPollResultAsync(
        ReadOnlyMemory<byte> raw, string analyzerType, string? sourceIp, CancellationToken ct = default)
        => ProcessAsync(RawMessageChannel.Poll, raw, sourceIp, ct, analyzerType);

    // escribe los archivos de exportacion de una muestra ya guardada. Devuelve true
    // si quedaron escritos. No lanza excepciones.
    public Task<bool> ExportAsync(Sample sample, CancellationToken ct = default)
        => _exporter.ExportAsync(sample, ct);

    // Vuelve a pasar por las reglas de correccion una muestra RETENIDA ya guardada, con
    // el punto de muestreo que alguien eligio a mano (o sin el, para probar de nuevo
    // con las reglas de ahora). Si queda corregida, se exporta. Devuelve la muestra
    // como quedo guardada.
    public async Task<Sample> ReviewHeldAsync(Sample held, string? assignedPoint, CancellationToken ct = default)
    {
        var reviewed = _correction.Apply(held, assignedPoint);
        await _samples.ReplaceAsync(reviewed, ct);
        if (reviewed.IsHeldFromExport) return reviewed;
        await _exporter.ExportAsync(reviewed, ct);
        Announce(reviewed);
        return reviewed;
    }

    // vuelve a interpretar el mensaje original de una muestra ya guardada (ver SampleReinterpreter)
    public Task<ReinterpretResult> ReinterpretAsync(RawMessage message, CancellationToken ct = default)
        => _reinterpreter.ReinterpretAsync(message, ct);

    private async Task<bool> ProcessAsync(
        RawMessageChannel channel,
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        CancellationToken ct,
        string? knownAnalyzerType = null)
    {
        var now = _time.GetUtcNow();
        var contentHash = SampleFinisher.HashOf(raw.Span);

        // 1) el mensaje original, antes que nada
        var rawId = await _journal.StoreAsync(channel, raw, contentHash, sourceIp, now, ct);

        // 2) quien lo interpreta, y 3) interpretar
        var interpreted = _interpretation.Interpret(channel, raw, knownAnalyzerType, sourceIp, now);
        if (interpreted.IsUnknown)
        {
            await _journal.UnknownAsync(rawId, raw, interpreted.AnalyzerType, sourceIp, interpreted.UnknownReason!, now, ct);
            return false;
        }
        if (interpreted.Failure is { } failure)
        {
            await _journal.ParseFailedAsync(rawId, interpreted.FailureLabel, failure, ct);
            ExceptionDispatchInfo.Capture(failure).Throw();   // se rechaza con el error del plugin, tal cual
        }

        var sample = interpreted.Sample!;

        // la muestra interpretada tiene que ser coherente antes de seguir
        if (sample.Validate() is { Count: > 0 } problems)
        {
            var invalid = new MalformedMessageException("la muestra interpretada no es válida: " + string.Join("; ", problems));
            await _journal.ParseFailedAsync(rawId, interpreted.AnalyzerType ?? sample.AnalyzerType, invalid, ct);
            throw invalid;
        }

        var analyzerType = interpreted.AnalyzerType ?? sample.AnalyzerType;
        sample = SampleFinisher.Finish(sample, contentHash) with { Channel = SampleComparison.ChannelName(channel) };

        // 4) catalogo. De un equipo deshabilitado se guarda el mensaje, no la muestra
        if (!await _catalog.RegisterContactAsync(sample, analyzerType, channel, sourceIp, now, ct))
        {
            await _journal.InstrumentDisabledAsync(rawId, sample.Serial.AsString, ct);
            return false;
        }

        // 5) repetida
        var stored = await _duplicates.FindAsync(sample, ct);
        if (stored.Incomplete is not null)
            return await CompleteStoredAsync(rawId, stored.Incomplete, sample, ct);
        if (stored.Changed is not null)
            return await UpdateStoredAsync(rawId, stored.Changed, sample, now, ct);
        if (stored.Duplicate)
        {
            await _journal.DuplicateAsync(rawId, sample, ct);
            return false;
        }

        // 5b) corregir. Sin reglas activas para este tipo de equipo, no cambia nada
        sample = _correction.Apply(sample);

        // 6) guardar la muestra
        try
        {
            await _samples.SaveReceivedSampleAsync(sample, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await _journal.SaveFailedAsync(rawId, "save_sample", sample, e.Message);
            throw;
        }

        // de aca en mas la muestra esta guardada: nada de lo que siga puede hacer
        // que se le responda "rechazado" al equipo
        await _exporter.TryAsync("mark_raw_processed", sample, () => _journal.ProcessedAsync(rawId, sample));
        await _exporter.TryAsync("increment_sample_count", sample, () => _catalog.CountSampleAsync(sample.Serial.AsString));

        // 7) exportar
        await _exporter.ExportAsync(sample, ct);

        // 8) avisar
        Announce(sample);
        return true;
    }

    // Completa una muestra guardada con el mismo ensayo recibido entero por otro
    // camino (ver DuplicateCheck). La muestra conserva su identidad (uuid) y cuando
    // se recibio por primera vez; no se cuenta como una muestra mas del equipo.
    private async Task<bool> CompleteStoredAsync(long rawId, Sample stored, Sample complete, CancellationToken ct)
    {
        var merged = _correction.Carry(stored, complete with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt });
        try
        {
            await _samples.ReplaceAsync(merged, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await _journal.SaveFailedAsync(rawId, "complete_sample", merged, e.Message);
            throw;
        }

        await _exporter.TryAsync("mark_raw_processed", merged, () => _journal.ProcessedAsync(rawId, merged));
        // se exporta de nuevo: los archivos anteriores salieron del ensayo incompleto
        await _exporter.ExportAsync(merged, ct);
        Announce(merged);
        return true;
    }

    // El equipo volvio a mandar un ensayo que ya estaba guardado, con algun dato distinto
    // (ver DuplicateCheck). Se hace lo mismo que IRIS: se actualiza lo guardado y NO se
    // vuelve a exportar, para que al LIMS no le llegue dos veces el mismo ensayo. Ademas
    // queda un aviso en la muestra y en el registro, porque lo que ya se exporto puede
    // tener los datos anteriores. La muestra conserva su identidad y cuando se recibio.
    private async Task<bool> UpdateStoredAsync(long rawId, Sample stored, Sample resent, DateTimeOffset now, CancellationToken ct)
    {
        var merged = _correction.Carry(stored, resent with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt });
        merged = SampleComparison.WithResentNote(merged, now);
        try
        {
            await _samples.ReplaceAsync(merged, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await _journal.SaveFailedAsync(rawId, "update_sample", merged, e.Message);
            throw;
        }

        await _exporter.TryAsync("mark_raw_processed", merged, () => _journal.ProcessedAsync(rawId, merged));
        _events.Publish(new DomainEvent.SampleUpdated(merged.Uuid, merged.Serial.AsString, merged.SampleIdentifier));
        return true;
    }

    private void Announce(Sample sample)
    {
        // a la pantalla van los valores que se informan (los corregidos, si los hay)
        var reported = sample.ForReporting();
        _events.Publish(new DomainEvent.SampleReceived(
            Uuid: sample.Uuid,
            Serial: sample.Serial.AsString,
            SampleIdentifier: sample.SampleIdentifier,
            Ibp: reported.Ibp,
            Fbp: reported.Fbp));
        if (sample.Correction is { Status: CorrectionStatus.Held } held)
            _events.Publish(new DomainEvent.SampleHeld(
                sample.Uuid, sample.Serial.AsString, sample.SampleIdentifier, held.Reason ?? string.Empty));
    }
}
