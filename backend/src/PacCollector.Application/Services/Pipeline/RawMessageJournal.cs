using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// LA BITACORA DEL MENSAJE ORIGINAL. Paso 1 del camino (guardar el mensaje tal
// como llego, antes que nada) y, despues, anotar en ese mismo registro que paso
// con el: no reconocido, no se pudo interpretar, repetido, equipo deshabilitado,
// procesado. Asi un mensaje nunca se pierde y siempre se sabe en que termino.
public sealed class RawMessageJournal
{
    private readonly IRawMessageStore _rawMessages;
    private readonly IFileWriter _files;
    private readonly IEventBus _events;

    public RawMessageJournal(IRawMessageStore rawMessages, IFileWriter files, IEventBus events)
    {
        _rawMessages = rawMessages;
        _files = files;
        _events = events;
    }

    // guarda el mensaje y devuelve su numero. Si no se puede guardar es el unico
    // caso en que el mensaje no queda en ningun lado: se avisa con un error propio.
    public async Task<long> StoreAsync(
        RawMessageChannel channel, ReadOnlyMemory<byte> raw, string contentHash, string? sourceIp, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            return await _rawMessages.StoreAsync(channel, raw, contentHash, sourceIp, now, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            throw new MessageNotStoredException(e.Message, e);
        }
    }

    // no hay quien lo interprete: no se sabe de que equipo es, o no hay plugin para ese tipo
    public async Task UnknownAsync(
        long rawId, ReadOnlyMemory<byte> raw, string? analyzerType, string? sourceIp, string reason, DateTimeOffset now, CancellationToken ct)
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

    // habia plugin pero no pudo interpretarlo, o la muestra que salio no es valida
    public async Task ParseFailedAsync(long rawId, string analyzerType, DomainException e, CancellationToken ct)
    {
        await _rawMessages.MarkAsync(rawId, RawMessageStatus.ParseFailed, e.Message, ct: ct);
        _events.Publish(new DomainEvent.PluginParseFailed(analyzerType, e.Message));
    }

    public Task InstrumentDisabledAsync(long rawId, string serial, CancellationToken ct)
        => _rawMessages.MarkAsync(rawId, RawMessageStatus.InstrumentDisabled,
            $"el equipo {serial} esta deshabilitado en el catalogo", ct: ct);

    public async Task DuplicateAsync(long rawId, Sample sample, CancellationToken ct)
    {
        await _rawMessages.MarkAsync(rawId, RawMessageStatus.Duplicate, ct: ct);
        _events.Publish(new DomainEvent.SampleDuplicateSkipped(sample.Serial.AsString, sample.SampleIdentifier));
    }

    // la muestra se interpreto pero no se pudo guardar. Si tampoco se puede anotar
    // eso, el mensaje queda como "recibido": no se tapa el error original.
    public async Task SaveFailedAsync(long rawId, string stage, Sample sample, string reason)
    {
        try { await _rawMessages.MarkAsync(rawId, RawMessageStatus.SaveFailed, reason); }
        catch (Exception e) when (e is not OutOfMemoryException) { /* el mensaje queda como "received" */ }
        _events.Publish(new DomainEvent.PersistenceFailed(stage, sample.Serial.AsString, sample.SampleIdentifier, reason));
    }

    public Task ProcessedAsync(long rawId, Sample sample)
        => _rawMessages.MarkAsync(rawId, RawMessageStatus.Processed, sampleUuid: sample.Uuid);
}
