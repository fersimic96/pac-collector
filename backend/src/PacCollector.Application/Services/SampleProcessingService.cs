using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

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
    private readonly IHostInfo? _host;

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
        _host = host;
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
        sample = Finish(sample, contentHash);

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
        var (duplicate, incomplete) = await FindStoredRunAsync(sample, ct);
        if (incomplete is not null)
            return await CompleteStoredAsync(rawId, incomplete, sample, ct);
        if (duplicate)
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
        // en Docker Desktop todo llega desde la misma direccion interna: no es la del
        // equipo y no se anota como suya (la del mensaje original se conserva igual)
        var address = _host?.IsSharedSourceAddress(sourceIp) == true ? null : sourceIp;
        var existing = await _instruments.FindBySerialAsync(serial, ct);
        if (existing is not null)
        {
            existing.Touch(address, now);
            await _instruments.UpsertOnContactAsync(existing, ct);
            return existing.Enabled;
        }

        var discovered = Instrument.NewDiscovered(AnalyzerSerial.Create(serial), analyzerType, address, now);
        discovered.Connection = channel switch
        {
            RawMessageChannel.Print => InstrumentConnection.Print,
            RawMessageChannel.Poll => InstrumentConnection.Poll,
            _ => InstrumentConnection.LimsEthernet,
        };
        await _instruments.UpsertOnContactAsync(discovered, ct);
        _events.Publish(new DomainEvent.InstrumentDiscovered(serial, analyzerType, address));
        return true;
    }

    // una muestra es repetida si ya hay una del mismo equipo nacida de un mensaje
    // identico, o del mismo ensayo (mismo identificador y misma hora de inicio).
    // Si el equipo no informa la hora de inicio, solo vale la primera regla: dos
    // ensayos distintos con el mismo identificador no se confunden.
    //
    // Un caso aparte: el mismo ensayo ya esta guardado pero INCOMPLETO (una
    // destilacion sin curva) y el que llega ahora lo trae completo. Pasa cuando un
    // equipo entrega el ensayo por dos caminos y llega primero el informe impreso.
    // Ahi no se descarta: se devuelve la muestra guardada, para completarla.
    private async Task<(bool Duplicate, Sample? Incomplete)> FindStoredRunAsync(Sample sample, CancellationToken ct)
    {
        var serial = sample.Serial.AsString;
        if (await _samples.ExistsWithContentAsync(serial, sample.ContentHash, ct)) return (true, null);
        if (sample.StartAt is not { } startAt) return (false, null);
        if (!await _samples.ExistsForRunAsync(serial, sample.SampleIdentifier, startAt, ct)) return (false, null);

        var stored = await _samples.FindForRunAsync(serial, sample.SampleIdentifier, startAt, ct: ct);
        return stored is not null && sample.Completes(stored) ? (false, stored) : (true, null);
    }

    // completa una muestra guardada con el mismo ensayo recibido entero por otro
    // camino. La muestra conserva su identidad (uuid) y cuando se recibio por
    // primera vez; no se cuenta como una muestra mas del equipo.
    private async Task<bool> CompleteStoredAsync(long rawId, Sample stored, Sample complete, CancellationToken ct)
    {
        var merged = complete with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt };
        var serial = merged.Serial.AsString;
        try
        {
            await _samples.ReplaceAsync(merged, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            await TryMarkAsync(rawId, RawMessageStatus.SaveFailed, e.Message);
            _events.Publish(new DomainEvent.PersistenceFailed("complete_sample", serial, merged.SampleIdentifier, e.Message));
            throw;
        }

        await TryAsync("mark_raw_processed", merged,
            () => _rawMessages.MarkAsync(rawId, RawMessageStatus.Processed, sampleUuid: merged.Uuid));
        // se exporta de nuevo: los archivos anteriores salieron del ensayo incompleto
        await ExportAsync(merged, ct);
        _events.Publish(new DomainEvent.SampleReceived(
            Uuid: merged.Uuid,
            Serial: serial,
            SampleIdentifier: merged.SampleIdentifier,
            Ibp: merged.Ibp,
            Fbp: merged.Fbp));
        return true;
    }

    // termina de armar una muestra recien interpretada: la huella del mensaje, un
    // identificador si el equipo no mando ninguno y los avisos de lo que le falta.
    // La muestra no se modifica: cada paso deja una copia con el dato nuevo.
    private static Sample Finish(Sample sample, string contentHash)
    {
        sample = sample with { ContentHash = contentHash };
        if (string.IsNullOrWhiteSpace(sample.SampleIdentifier))
            sample = sample with { SampleIdentifier = SynthesizeSampleId(sample) };
        var missing = sample.CompletenessWarnings().Where(w => !sample.Warnings.Contains(w)).ToList();
        if (missing.Count > 0)
            sample = sample with { Warnings = [.. sample.Warnings, .. missing] };
        return sample;
    }

    // ── volver a interpretar una muestra guardada ──────────────────────────────

    // Vuelve a interpretar el mensaje original de una muestra ya guardada, con los
    // plugins de ahora, y actualiza la muestra si algo cambia. Sirve cuando se
    // corrige como se lee un dato (la hora, el numero de serie): las muestras
    // viejas quedaron con el dato mal y el mensaje original sigue guardado.
    //
    // Solo cambia la muestra en la base. No vuelve a escribir los archivos de
    // exportacion (el LIMS recibiria el mismo ensayo dos veces) ni borra nada.
    // Si no se puede interpretar, la muestra queda como estaba.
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
        var contentHash = Convert.ToHexStringLower(SHA256.HashData(raw.Span));
        if (!string.Equals(contentHash, stored.ContentHash, StringComparison.OrdinalIgnoreCase))
            return ReinterpretResult.Skip("la muestra se armó con otro mensaje");

        Sample? parsed;
        try
        {
            parsed = InterpretAgain(message.Channel, raw, stored);
        }
        catch (DomainException e)
        {
            return ReinterpretResult.Skip($"el plugin no pudo interpretarlo: {e.Message}");
        }
        if (parsed is null)
            return ReinterpretResult.Skip("no hay un plugin activo que lo interprete");
        if (parsed.Validate() is { Count: > 0 } problems)
            return ReinterpretResult.Skip("la muestra interpretada no es válida: " + string.Join("; ", problems));

        var updated = Finish(parsed with { Uuid = stored.Uuid, ReceivedAt = stored.ReceivedAt }, contentHash);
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

    // interpreta de nuevo el mensaje de una muestra guardada. No anota nada en
    // ningun lado. Devuelve null si hoy no hay un plugin activo para ese mensaje.
    private Sample? InterpretAgain(RawMessageChannel channel, ReadOnlyMemory<byte> raw, Sample stored)
    {
        switch (channel)
        {
            case RawMessageChannel.Poll:
                return FindInterpreterForType(stored.AnalyzerType).Interpreter
                    ?.ParseMessage(raw, stored.SourceIp, stored.ReceivedAt);
            case RawMessageChannel.Lims:
                return FindLimsInterpreter(raw).Interpreter
                    ?.ParseMessage(raw, stored.SourceIp, stored.ReceivedAt);
            default:
                DomainException? last = null;
                foreach (var candidate in _plugins.FindPrintCandidates(raw))
                {
                    try { return candidate.ParsePrintMessage(raw, stored.SourceIp, stored.ReceivedAt); }
                    catch (DomainException e) { last = e; }
                }
                if (last is not null) throw last;
                return null;
        }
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
           && a.Warnings.SequenceEqual(b.Warnings);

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
