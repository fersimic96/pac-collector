using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Services;

// El camino que sigue cada mensaje que llega de un equipo, por red o por impresion.
//
// Orden, siempre el mismo:
//   1) guardar el mensaje original tal como llego        -> desde aca no se pierde
//   2) buscar quien lo sabe interpretar (el plugin)
//   3) interpretarlo: sale una muestra
//   4) anotar el equipo en el catalogo; si esta deshabilitado, cortar
//   5) ver si la muestra ya estaba guardada (repetida)
//   6) guardar la muestra en la base                     -> recien aca se le confirma al equipo
//   7) escribir los archivos de exportacion
//   8) avisar a la pantalla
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
    private readonly IPluginRegistry _plugins;
    private readonly ISampleRepository _samples;
    private readonly IInstrumentRepository _instruments;
    private readonly IRawMessageStore _rawMessages;
    private readonly IFileWriter _files;
    private readonly IEventBus _events;
    private readonly TimeProvider _time;

    public SampleProcessingService(
        IPluginRegistry plugins,
        ISampleRepository samples,
        IInstrumentRepository instruments,
        IRawMessageStore rawMessages,
        IFileWriter files,
        IEventBus events,
        TimeProvider time)
    {
        _plugins = plugins;
        _samples = samples;
        _instruments = instruments;
        _rawMessages = rawMessages;
        _files = files;
        _events = events;
        _time = time;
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

    private async Task<bool> ProcessAsync(
        RawMessageChannel channel,
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        CancellationToken ct,
        string? knownAnalyzerType = null)
    {
        var now = _time.GetUtcNow();
        var contentHash = Convert.ToHexStringLower(SHA256.HashData(raw.Span));

        // 1) el mensaje original, antes que nada
        long rawId;
        try
        {
            rawId = await _rawMessages.StoreAsync(channel, raw, contentHash, sourceIp, now, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            // el unico caso en que el mensaje no queda en ningun lado
            throw new MessageNotStoredException(e.Message, e);
        }

        // 2) quien lo interpreta, y 3) interpretar
        Sample sample;
        string? analyzerType;
        if (channel is RawMessageChannel.Lims or RawMessageChannel.Poll)
        {
            var (interpreter, type, unknownReason) = channel == RawMessageChannel.Poll
                ? FindInterpreterForType(knownAnalyzerType!)
                : FindLimsInterpreter(raw);
            analyzerType = type;
            if (interpreter is null)
            {
                await HandleUnknownAsync(rawId, raw, analyzerType, sourceIp, unknownReason!, now, ct);
                return false;
            }
            try
            {
                sample = interpreter.ParseMessage(raw, sourceIp, now);
            }
            catch (DomainException e)
            {
                await ParseFailedAsync(rawId, analyzerType ?? "lims", e, ct);
                throw;
            }
        }
        else
        {
            analyzerType = null;
            var candidates = _plugins.FindPrintCandidates(raw);
            if (candidates.Count == 0)
            {
                await HandleUnknownAsync(rawId, raw, null, sourceIp, "no print plugin matched", now, ct);
                return false;
            }
            sample = await ParseWithFirstThatWorksAsync(rawId, candidates, raw, sourceIp, now, ct);
        }

        // la muestra interpretada tiene que ser coherente antes de seguir
        if (sample.Validate() is { Count: > 0 } problems)
        {
            var invalid = new MalformedMessageException("la muestra interpretada no es válida: " + string.Join("; ", problems));
            await ParseFailedAsync(rawId, analyzerType ?? sample.AnalyzerType, invalid, ct);
            throw invalid;
        }

        analyzerType ??= sample.AnalyzerType;
        // la muestra no se modifica: se hace una copia con el dato nuevo
        sample = sample with { ContentHash = contentHash };
        if (string.IsNullOrWhiteSpace(sample.SampleIdentifier))
            sample = sample with { SampleIdentifier = SynthesizeSampleId(sample) };

        var serial = sample.Serial.AsString;

        // 4) catalogo
        var enabled = await RegisterContactAsync(sample, analyzerType, channel, sourceIp, now, ct);
        if (!enabled)
        {
            await _rawMessages.MarkAsync(rawId, RawMessageStatus.InstrumentDisabled,
                $"el equipo {serial} esta deshabilitado en el catalogo", ct: ct);
            return false;
        }

        // 5) repetida
        if (await IsDuplicateAsync(sample, ct))
        {
            await _rawMessages.MarkAsync(rawId, RawMessageStatus.Duplicate, ct: ct);
            _events.Publish(new DomainEvent.SampleDuplicateSkipped(serial, sample.SampleIdentifier));
            return false;
        }

        // 6) guardar la muestra
        try
        {
            await _samples.SaveReceivedSampleAsync(sample, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await TryMarkAsync(rawId, RawMessageStatus.SaveFailed, e.Message);
            _events.Publish(new DomainEvent.PersistenceFailed("save_sample", serial, sample.SampleIdentifier, e.Message));
            throw;
        }

        // de aca en mas la muestra esta guardada: nada de lo que siga puede hacer
        // que se le responda "rechazado" al equipo
        await TryAsync("mark_raw_processed", sample,
            () => _rawMessages.MarkAsync(rawId, RawMessageStatus.Processed, sampleUuid: sample.Uuid));
        await TryAsync("increment_sample_count", sample,
            () => _instruments.IncrementSampleCountAsync(serial));

        // 7) exportar
        await ExportAsync(sample, ct);

        // 8) avisar
        _events.Publish(new DomainEvent.SampleReceived(
            Uuid: sample.Uuid,
            Serial: serial,
            SampleIdentifier: sample.SampleIdentifier,
            Ibp: sample.Ibp,
            Fbp: sample.Fbp));
        return true;
    }

    // escribe los archivos de exportacion de una muestra ya guardada y anota como
    // termino. Devuelve true si quedaron escritos. No lanza excepciones.
    public async Task<bool> ExportAsync(Sample sample, CancellationToken ct = default)
    {
        try
        {
            await _files.WriteSampleArtifactsAsync(sample, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await TryAsync("mark_export_failed", sample, () => _samples.MarkExportFailedAsync(sample.Uuid, e.Message));
            _events.Publish(new DomainEvent.PersistenceFailed(
                "write_artifacts", sample.Serial.AsString, sample.SampleIdentifier, e.Message));
            return false;
        }

        await TryAsync("mark_exported", sample, () => _samples.MarkExportedAsync(sample.Uuid));
        return true;
    }

    // varios interpretes de impresion pueden reconocer el mismo informe: se prueba
    // cada uno en orden y se usa el primero que lo interpreta. Si ninguno puede,
    // se rechaza con el motivo del ultimo.
    private async Task<Sample> ParseWithFirstThatWorksAsync(
        long rawId,
        IReadOnlyList<IPrintInterpreter> candidates,
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        DateTimeOffset now,
        CancellationToken ct)
    {
        DomainException? last = null;
        foreach (var candidate in candidates)
        {
            try
            {
                return candidate.ParsePrintMessage(raw, sourceIp, now);
            }
            catch (DomainException e)
            {
                last = e;
            }
        }
        await ParseFailedAsync(rawId, "print", last!, ct);
        throw last!;
    }

    private async Task ParseFailedAsync(long rawId, string analyzerType, DomainException e, CancellationToken ct)
    {
        await _rawMessages.MarkAsync(rawId, RawMessageStatus.ParseFailed, e.Message, ct: ct);
        _events.Publish(new DomainEvent.PluginParseFailed(analyzerType, e.Message));
    }

    private (IMessageInterpreter? Interpreter, string? AnalyzerType, string? Reason) FindInterpreterForType(string analyzerType)
    {
        var interpreter = _plugins.FindForType(analyzerType);
        return interpreter is null
            ? (null, analyzerType, $"no plugin registered for AnalyzerType '{analyzerType}'")
            : (interpreter, analyzerType, null);
    }

    private (IMessageInterpreter? Interpreter, string? AnalyzerType, string? Reason) FindLimsInterpreter(ReadOnlyMemory<byte> raw)
    {
        var text = MessageText.Decode(raw.Span);

        string? analyzerType;
        try
        {
            using var doc = JsonDocument.Parse(text);
            analyzerType = doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("AnalyzerType", out var t)
                && t.ValueKind == JsonValueKind.String
                    ? t.GetString()?.Trim()
                    : null;
        }
        catch (JsonException) { return (null, null, "invalid JSON"); }

        if (string.IsNullOrEmpty(analyzerType))
            return (null, null, "missing AnalyzerType field");

        var interpreter = _plugins.FindForType(analyzerType);
        return interpreter is null
            ? (null, analyzerType, $"no plugin registered for AnalyzerType '{analyzerType}'")
            : (interpreter, analyzerType, null);
    }

    private async Task HandleUnknownAsync(
        long rawId,
        ReadOnlyMemory<byte> raw,
        string? analyzerType,
        string? sourceIp,
        string reason,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await _rawMessages.MarkAsync(rawId, RawMessageStatus.Unknown, reason, ct: ct);

        // ademas se deja una copia como archivo, para quien revise la carpeta a mano.
        // Si esa copia falla no importa: el mensaje ya esta en la base.
        var savedPath = string.Empty;
        try
        {
            savedPath = (await _files.WriteUnknownPayloadAsync(raw, analyzerType, sourceIp, reason, now, ct)).Path;
        }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
        {
            _events.Publish(new DomainEvent.PersistenceFailed("write_unknown_payload", null, null, e.Message));
        }

        _events.Publish(new DomainEvent.UnknownPayloadReceived(
            AnalyzerType: analyzerType,
            SourceIp: sourceIp,
            Bytes: (ulong)raw.Length,
            Reason: reason,
            SavedPath: savedPath));
    }

    // anota el contacto en el catalogo (lo crea si es nuevo) y devuelve si el
    // equipo esta habilitado
    private async Task<bool> RegisterContactAsync(
        Sample sample,
        string analyzerType,
        RawMessageChannel channel,
        string? sourceIp,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var serial = sample.Serial.AsString;
        var existing = await _instruments.FindBySerialAsync(serial, ct);
        if (existing is not null)
        {
            existing.Touch(sourceIp, now);
            await _instruments.UpsertOnContactAsync(existing, ct);
            return existing.Enabled;
        }

        var discovered = Instrument.NewDiscovered(AnalyzerSerial.Create(serial), analyzerType, sourceIp, now);
        discovered.Connection = channel switch
        {
            RawMessageChannel.Print => InstrumentConnection.Print,
            RawMessageChannel.Poll => InstrumentConnection.Poll,
            _ => InstrumentConnection.LimsEthernet,
        };
        await _instruments.UpsertOnContactAsync(discovered, ct);
        _events.Publish(new DomainEvent.InstrumentDiscovered(serial, analyzerType, sourceIp));
        return true;
    }

    // una muestra es repetida si ya hay una del mismo equipo nacida de un mensaje
    // identico, o del mismo ensayo (mismo identificador y misma hora de inicio).
    // Si el equipo no informa la hora de inicio, solo vale la primera regla: dos
    // ensayos distintos con el mismo identificador no se confunden.
    private async Task<bool> IsDuplicateAsync(Sample sample, CancellationToken ct)
    {
        var serial = sample.Serial.AsString;
        if (await _samples.ExistsWithContentAsync(serial, sample.ContentHash, ct)) return true;
        return sample.StartAt is { } startAt
            && await _samples.ExistsForRunAsync(serial, sample.SampleIdentifier, startAt, ct);
    }

    private async Task TryMarkAsync(long rawId, RawMessageStatus status, string reason)
    {
        try { await _rawMessages.MarkAsync(rawId, status, reason); }
        catch (Exception e) when (e is not OutOfMemoryException) { /* el mensaje queda como "received" */ }
    }

    // pasos posteriores al guardado: si fallan se avisa, pero no se corta el camino
    private async Task TryAsync(string stage, Sample sample, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _events.Publish(new DomainEvent.PersistenceFailed(
                stage, sample.Serial.AsString, sample.SampleIdentifier, e.Message));
        }
    }

    // identificador para una muestra que llego sin uno. Sale del contenido del
    // mensaje, asi que el mismo mensaje da siempre el mismo identificador.
    private static string SynthesizeSampleId(Sample sample)
    {
        var seed = $"{sample.Serial.AsString}|{sample.StartAt?.ToUnixTimeMilliseconds() ?? 0}|{sample.ContentHash}";
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));
        return $"auto-{hash[..10]}";
    }
}
