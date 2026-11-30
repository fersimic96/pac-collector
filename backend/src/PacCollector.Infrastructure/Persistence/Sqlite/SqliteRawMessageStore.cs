using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Persistence.Sqlite;

// cada mensaje recibido, tal como llego, con lo que paso despues
public sealed class SqliteRawMessageStore : IRawMessageStore
{
    private readonly SqliteDatabase _db;

    public SqliteRawMessageStore(SqliteDatabase db) => _db = db;

    public async Task<long> StoreAsync(
        RawMessageChannel channel,
        ReadOnlyMemory<byte> raw,
        string contentHash,
        string? sourceIp,
        DateTimeOffset receivedAt,
        CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO raw_messages (received_at, channel, source_ip, content_hash, bytes, status)
            VALUES ($at, $channel, $ip, $hash, $bytes, 'received');
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$at", SqliteDatabase.ToMs(receivedAt));
        cmd.Parameters.AddWithValue("$channel", ChannelText(channel));
        cmd.Parameters.AddWithValue("$ip", SqliteDatabase.DbValue(sourceIp));
        cmd.Parameters.AddWithValue("$hash", contentHash);
        cmd.Parameters.AddWithValue("$bytes", raw.ToArray());
        return (long)(await cmd.ExecuteScalarAsync(ct) ?? 0L);
    }

    public async Task MarkAsync(
        long id,
        RawMessageStatus status,
        string? reason = null,
        string? sampleUuid = null,
        CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE raw_messages SET status = $status, reason = $reason, sample_uuid = $uuid WHERE id = $id;";
        cmd.Parameters.AddWithValue("$status", StatusText(status));
        cmd.Parameters.AddWithValue("$reason", SqliteDatabase.DbValue(reason));
        cmd.Parameters.AddWithValue("$uuid", SqliteDatabase.DbValue(sampleUuid));
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<RawMessage>> ListRecentAsync(
        uint limit, RawMessageStatus? status = null, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT id, received_at, channel, source_ip, status, reason, sample_uuid, length(bytes)
            FROM raw_messages {(status is null ? "" : "WHERE status = $status")}
            ORDER BY id DESC LIMIT $limit;
            """;
        if (status is { } st) cmd.Parameters.AddWithValue("$status", StatusText(st));
        cmd.Parameters.AddWithValue("$limit", (long)limit);

        return await ReadMessagesAsync(cmd, ct);
    }

    public async Task<IReadOnlyList<RawMessage>> ListByStatusAsync(
        RawMessageStatus status, long afterId, uint limit, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, received_at, channel, source_ip, status, reason, sample_uuid, length(bytes)
            FROM raw_messages WHERE status = $status AND id > $after
            ORDER BY id LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$status", StatusText(status));
        cmd.Parameters.AddWithValue("$after", afterId);
        cmd.Parameters.AddWithValue("$limit", (long)limit);
        return await ReadMessagesAsync(cmd, ct);
    }

    private static async Task<IReadOnlyList<RawMessage>> ReadMessagesAsync(Microsoft.Data.Sqlite.SqliteCommand cmd, CancellationToken ct)
    {
        var list = new List<RawMessage>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            list.Add(new RawMessage(
                Id: reader.GetInt64(0),
                ReceivedAt: SqliteDatabase.FromMs(reader.GetInt64(1)),
                Channel: reader.GetString(2) switch { "print" => RawMessageChannel.Print, "poll" => RawMessageChannel.Poll, _ => RawMessageChannel.Lims },
                SourceIp: reader.IsDBNull(3) ? null : reader.GetString(3),
                Status: ParseStatus(reader.GetString(4)),
                Reason: reader.IsDBNull(5) ? null : reader.GetString(5),
                SampleUuid: reader.IsDBNull(6) ? null : reader.GetString(6),
                Bytes: reader.GetInt32(7)));
        }
        return list;
    }

    public async Task<ReadOnlyMemory<byte>?> GetBytesAsync(long id, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT bytes FROM raw_messages WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        if (await cmd.ExecuteScalarAsync(ct) is not byte[] bytes) return null;
        return new ReadOnlyMemory<byte>(bytes);
    }

    private static string ChannelText(RawMessageChannel c) => c switch
    {
        RawMessageChannel.Print => "print",
        RawMessageChannel.Poll => "poll",
        _ => "lims",
    };

    private static string StatusText(RawMessageStatus s) => s switch
    {
        RawMessageStatus.Received => "received",
        RawMessageStatus.Processed => "processed",
        RawMessageStatus.Unknown => "unknown",
        RawMessageStatus.ParseFailed => "parse_failed",
        RawMessageStatus.Duplicate => "duplicate",
        RawMessageStatus.InstrumentDisabled => "instrument_disabled",
        RawMessageStatus.SaveFailed => "save_failed",
        _ => "received",
    };

    private static RawMessageStatus ParseStatus(string s) => s switch
    {
        "processed" => RawMessageStatus.Processed,
        "unknown" => RawMessageStatus.Unknown,
        "parse_failed" => RawMessageStatus.ParseFailed,
        "duplicate" => RawMessageStatus.Duplicate,
        "instrument_disabled" => RawMessageStatus.InstrumentDisabled,
        "save_failed" => RawMessageStatus.SaveFailed,
        _ => RawMessageStatus.Received,
    };
}
