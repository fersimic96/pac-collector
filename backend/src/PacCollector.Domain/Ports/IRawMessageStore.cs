namespace PacCollector.Domain.Ports;

// por donde llego un mensaje
public enum RawMessageChannel { Lims, Print, Poll }

// que paso con un mensaje despues de guardarlo
public enum RawMessageStatus
{
    Received,            // guardado, todavia sin procesar (o el proceso se corto)
    Processed,           // dio origen a una muestra
    Unknown,             // no se pudo saber de que equipo es, o no hay plugin para ese tipo
    ParseFailed,         // habia plugin pero no pudo interpretarlo
    Duplicate,           // la muestra ya estaba guardada
    InstrumentDisabled,  // el equipo esta deshabilitado en el catalogo
    SaveFailed,          // se interpreto pero no se pudo guardar la muestra
}

public sealed record RawMessage(
    long Id,
    DateTimeOffset ReceivedAt,
    RawMessageChannel Channel,
    string? SourceIp,
    RawMessageStatus Status,
    string? Reason,
    string? SampleUuid,
    int Bytes);

// contrato para guardar cada mensaje tal como llego, ANTES de intentar
// interpretarlo. Asi un mensaje nunca se pierde: si despues algo falla, el
// original sigue guardado con el motivo.
public interface IRawMessageStore
{
    // guarda el mensaje de forma duradera y devuelve su numero
    Task<long> StoreAsync(
        RawMessageChannel channel,
        ReadOnlyMemory<byte> raw,
        string contentHash,
        string? sourceIp,
        DateTimeOffset receivedAt,
        CancellationToken ct = default);

    Task MarkAsync(
        long id,
        RawMessageStatus status,
        string? reason = null,
        string? sampleUuid = null,
        CancellationToken ct = default);

    // los ultimos mensajes, del mas nuevo al mas viejo; con status se filtra
    Task<IReadOnlyList<RawMessage>> ListRecentAsync(
        uint limit,
        RawMessageStatus? status = null,
        CancellationToken ct = default);

    // los mensajes en ese estado con numero mayor que afterId, del mas viejo al mas
    // nuevo. Sirve para recorrerlos todos por tandas.
    Task<IReadOnlyList<RawMessage>> ListByStatusAsync(
        RawMessageStatus status,
        long afterId,
        uint limit,
        CancellationToken ct = default);

    Task<ReadOnlyMemory<byte>?> GetBytesAsync(long id, CancellationToken ct = default);
}
