using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// lista los ultimos mensajes recibidos, con lo que paso con cada uno. Sirve para
// ver que llego y por que algo no se convirtio en muestra.
public sealed class ListRawMessagesUseCase
{
    private const uint MaxLimit = 500;

    private readonly IRawMessageStore _rawMessages;

    public ListRawMessagesUseCase(IRawMessageStore rawMessages) => _rawMessages = rawMessages;

    // status: null para todos, o el nombre de un estado ("unknown", "parse_failed", ...).
    // Devuelve null si el nombre del estado no existe.
    public async Task<IReadOnlyList<RawMessage>?> ExecuteAsync(uint limit, string? status, CancellationToken ct = default)
    {
        RawMessageStatus? parsed = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.Replace("_", "", StringComparison.Ordinal);
            if (!Enum.TryParse<RawMessageStatus>(normalized, ignoreCase: true, out var value)) return null;
            parsed = value;
        }
        return await _rawMessages.ListRecentAsync(Math.Clamp(limit, 1, MaxLimit), parsed, ct);
    }
}

// devuelve el contenido original de un mensaje, o null si no existe
public sealed class GetRawMessageContentUseCase
{
    private readonly IRawMessageStore _rawMessages;

    public GetRawMessageContentUseCase(IRawMessageStore rawMessages) => _rawMessages = rawMessages;

    public Task<ReadOnlyMemory<byte>?> ExecuteAsync(long id, CancellationToken ct = default)
        => _rawMessages.GetBytesAsync(id, ct);
}
