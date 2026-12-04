using System.Runtime.ExceptionServices;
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
//   6) guardar la muestra en la base                     -> recien aca se le confirma al equipo
//   7) escribir los archivos propios y el de la carpeta destino -> SampleExporter
//      (si el equipo todavia no tiene carpeta, la muestra queda esperandola)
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
        IHostInfo? host = null)
    {
        _samples = samples;
        _events = events;
        _time = time;

        _journal = new RawMessageJournal(rawMessages, files, events);
        _interpretation = new MessageInterpretation(plugins);
        _catalog = new InstrumentCatalogStep(instruments, events, host);
        _duplicates = new DuplicateCheck(samples);
        _exporter = new SampleExporter(files, samples, events);
        _reinterpreter = new SampleReinterpreter(_interpretation, samples, rawMessages);
    }

    public async Task<bool> ProcessRawMessageAsync(ReadOnlyMemory<byte> raw, string? sourceIp, CancellationToken ct = default)
        => await ProcessAsync(RawMessageChannel.Lims, raw, sourceIp, ct) == ProcessOutcome.Saved;

    public async Task<bool> ProcessPrintMessageAsync(ReadOnlyMemory<byte> raw, string? sourceIp, CancellationToken ct = default)
        => await ProcessAsync(RawMessageChannel.Print, raw, sourceIp, ct) == ProcessOutcome.Saved;

    // un resultado que entrego un equipo al que se le pregunto. El tipo de equipo
    // no viene en el mensaje: lo sabe el conector por el catalogo.
    // Devuelve true si se guardo una muestra nueva.
    public async Task<bool> ProcessPollResultAsync(
        ReadOnlyMemory<byte> raw, string analyzerType, string? sourceIp, CancellationToken ct = default)
        => await ProcessPollResultOutcomeAsync(raw, analyzerType, sourceIp, ct) == ProcessOutcome.Saved;

    // lo mismo, pero diciendo en que quedo el resultado. El conector por consulta lo
    // necesita para saber si le puede confirmar el resultado al equipo: se confirma
    // lo que quedo guardado, sea recien o de antes.
    public Task<ProcessOutcome> ProcessPollResultOutcomeAsync(
        ReadOnlyMemory<byte> raw, string analyzerType, string? sourceIp, CancellationToken ct = default)
        => ProcessAsync(RawMessageChannel.Poll, raw, sourceIp, ct, analyzerType);

    // escribe los archivos de una muestra ya guardada: los propios del programa y el de
    // la carpeta destino. Devuelve true si los propios quedaron escritos. No lanza excepciones.
    public Task<bool> ExportAsync(Sample sample, CancellationToken ct = default)
        => _exporter.ExportAsync(sample, ct);

    // solo los archivos propios del programa (para reintentar una exportacion que fallo)
    public Task<bool> ExportOwnFilesAsync(Sample sample, CancellationToken ct = default)
        => _exporter.WriteOwnFilesAsync(sample, ct);

    // solo el archivo de la carpeta destino del equipo (para bajar las que la esperaban)
    public Task<FolderDelivery> DeliverToFolderAsync(Sample sample, CancellationToken ct = default)
        => _exporter.DeliverToFolderAsync(sample, ct);

    // vuelve a interpretar el mensaje original de una muestra ya guardada (ver SampleReinterpreter)
    public Task<ReinterpretResult> ReinterpretAsync(RawMessage message, CancellationToken ct = default)
        => _reinterpreter.ReinterpretAsync(message, ct);

    private async Task<ProcessOutcome> ProcessAsync(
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
            return ProcessOutcome.NotStored;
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
            return ProcessOutcome.NotStored;
        }

        // 5) repetida
        var stored = await _duplicates.FindAsync(sample, ct);
        if (stored.Incomplete is not null)
        {
            await CompleteStoredAsync(rawId, stored.Incomplete, sample, ct);
            return ProcessOutcome.Saved;
        }
        if (stored.Changed is not null)
        {
            await UpdateStoredAsync(rawId, stored.Changed, sample, now, ct);
            return ProcessOutcome.Saved;
        }
        if (stored.Duplicate)
        {
            await _journal.DuplicateAsync(rawId, sample, ct);
            return ProcessOutcome.AlreadyStored;
        }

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
        return ProcessOutcome.Saved;
    }

    // Completa una muestra guardada con el mismo ensayo recibido entero por otro
    // camino (ver DuplicateCheck). La muestra conserva su identidad (uuid) y cuando
    // se recibio por primera vez; no se cuenta como una muestra mas del equipo.
    private async Task CompleteStoredAsync(long rawId, Sample stored, Sample complete, CancellationToken ct)
    {
        var merged = complete with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt };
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
    }

    // El equipo volvio a mandar un ensayo que ya estaba guardado, con algun dato distinto
    // (ver DuplicateCheck). Se hace lo mismo que IRIS: se actualiza lo guardado y NO se
    // vuelve a exportar, para que al LIMS no le llegue dos veces el mismo ensayo. Ademas
    // queda un aviso en la muestra y en el registro, porque lo que ya se exporto puede
    // tener los datos anteriores. La muestra conserva su identidad y cuando se recibio.
    private async Task UpdateStoredAsync(long rawId, Sample stored, Sample resent, DateTimeOffset now, CancellationToken ct)
    {
        var merged = resent with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt };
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
    }

    private void Announce(Sample sample)
        => _events.Publish(new DomainEvent.SampleReceived(
            Uuid: sample.Uuid,
            Serial: sample.Serial.AsString,
            SampleIdentifier: sample.SampleIdentifier,
            Ibp: sample.Ibp,
            Fbp: sample.Fbp));
}
