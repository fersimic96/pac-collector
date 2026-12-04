using System.Text.Json;
using Microsoft.Data.Sqlite;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Persistence.Sqlite;

// las muestras, guardadas en la base. Las columnas sueltas son para buscar y
// filtrar; la muestra completa va en "payload" como JSON.
public sealed class SqliteSampleRepository : ISampleRepository
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly SqliteDatabase _db;

    public SqliteSampleRepository(SqliteDatabase db) => _db = db;

    public async Task SaveReceivedSampleAsync(Sample sample, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO samples (uuid, serial, analyzer_type, sample_identifier, program, operator,
                                 start_at, received_at, content_hash, export_state, folder_state, payload)
            VALUES ($uuid, $serial, $type, $sid, $program, $operator,
                    $start, $received, $hash, 'pending', 'waiting', $payload);
            """;
        cmd.Parameters.AddWithValue("$uuid", sample.Uuid);
        cmd.Parameters.AddWithValue("$serial", sample.Serial.AsString);
        cmd.Parameters.AddWithValue("$type", sample.AnalyzerType);
        cmd.Parameters.AddWithValue("$sid", sample.SampleIdentifier);
        cmd.Parameters.AddWithValue("$program", SqliteDatabase.DbValue(sample.Program));
        cmd.Parameters.AddWithValue("$operator", SqliteDatabase.DbValue(sample.Operator));
        cmd.Parameters.AddWithValue("$start", SqliteDatabase.DbValue(sample.StartAt is { } s ? SqliteDatabase.ToMs(s) : null));
        cmd.Parameters.AddWithValue("$received", SqliteDatabase.ToMs(sample.ReceivedAt));
        cmd.Parameters.AddWithValue("$hash", sample.ContentHash);
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(SampleRecord.FromEntity(sample), Json));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<Sample?> FindByUuidAsync(string uuid, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM samples WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$uuid", uuid);
        var payload = await cmd.ExecuteScalarAsync(ct) as string;
        return payload is null ? null : Parse(payload);
    }

    public async Task<bool> ExistsForRunAsync(
        string serial, string sampleIdentifier, DateTimeOffset startAt, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (SELECT 1 FROM samples
                           WHERE serial = $serial AND sample_identifier = $sid AND start_at = $start);
            """;
        cmd.Parameters.AddWithValue("$serial", serial);
        cmd.Parameters.AddWithValue("$sid", sampleIdentifier);
        cmd.Parameters.AddWithValue("$start", SqliteDatabase.ToMs(startAt));
        return (long)(await cmd.ExecuteScalarAsync(ct) ?? 0L) != 0;
    }

    public async Task<Sample?> FindForRunAsync(
        string serial, string sampleIdentifier, DateTimeOffset startAt, string? exceptUuid = null, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT payload FROM samples
            WHERE serial = $serial AND sample_identifier = $sid AND start_at = $start
              AND ($except IS NULL OR uuid <> $except)
            ORDER BY received_at, uuid LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$serial", serial);
        cmd.Parameters.AddWithValue("$sid", sampleIdentifier);
        cmd.Parameters.AddWithValue("$start", SqliteDatabase.ToMs(startAt));
        cmd.Parameters.AddWithValue("$except", SqliteDatabase.DbValue(exceptUuid));
        var payload = await cmd.ExecuteScalarAsync(ct) as string;
        return payload is null ? null : Parse(payload);
    }

    // las columnas sueltas se actualizan junto con el contenido: son las que se usan para buscar
    public async Task ReplaceAsync(Sample sample, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE samples
            SET serial = $serial, analyzer_type = $type, sample_identifier = $sid, program = $program,
                operator = $operator, start_at = $start, content_hash = $hash, payload = $payload
            WHERE uuid = $uuid;
            """;
        cmd.Parameters.AddWithValue("$uuid", sample.Uuid);
        cmd.Parameters.AddWithValue("$serial", sample.Serial.AsString);
        cmd.Parameters.AddWithValue("$type", sample.AnalyzerType);
        cmd.Parameters.AddWithValue("$sid", sample.SampleIdentifier);
        cmd.Parameters.AddWithValue("$program", SqliteDatabase.DbValue(sample.Program));
        cmd.Parameters.AddWithValue("$operator", SqliteDatabase.DbValue(sample.Operator));
        cmd.Parameters.AddWithValue("$start", SqliteDatabase.DbValue(sample.StartAt is { } s ? SqliteDatabase.ToMs(s) : null));
        cmd.Parameters.AddWithValue("$hash", sample.ContentHash);
        cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(SampleRecord.FromEntity(sample), Json));
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            throw new InvalidOperationException($"no hay una muestra guardada con la uuid {sample.Uuid}");
    }

    public async Task<bool> ExistsWithContentAsync(string serial, string contentHash, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM samples WHERE serial = $serial AND content_hash = $hash);";
        cmd.Parameters.AddWithValue("$serial", serial);
        cmd.Parameters.AddWithValue("$hash", contentHash);
        return (long)(await cmd.ExecuteScalarAsync(ct) ?? 0L) != 0;
    }

    public async Task<IReadOnlyList<Sample>> ListPaginatedAsync(
        SampleQueryFilters filters, uint offset, uint limit, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        var where = BuildWhere(filters, cmd);
        cmd.CommandText = $"SELECT payload FROM samples {where} ORDER BY {OrderBy(filters)} LIMIT $limit OFFSET $offset;";
        cmd.Parameters.AddWithValue("$limit", (long)limit);
        cmd.Parameters.AddWithValue("$offset", (long)offset);
        return await ReadSamplesAsync(cmd, ct);
    }

    public async Task<ulong> CountAsync(SampleQueryFilters filters, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        var where = BuildWhere(filters, cmd);
        cmd.CommandText = $"SELECT COUNT(*) FROM samples {where};";
        return (ulong)(long)(await cmd.ExecuteScalarAsync(ct) ?? 0L);
    }

    public async Task<ulong> CountReceivedSinceAsync(DateTimeOffset since, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM samples WHERE received_at >= $since;";
        cmd.Parameters.AddWithValue("$since", SqliteDatabase.ToMs(since));
        return (ulong)(long)(await cmd.ExecuteScalarAsync(ct) ?? 0L);
    }

    public async Task MarkExportedAsync(string uuid, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE samples SET export_state = 'exported', export_error = NULL, exported_at = $now WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$now", SqliteDatabase.ToMs(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("$uuid", uuid);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MarkExportFailedAsync(string uuid, string reason, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE samples SET export_state = 'failed', export_error = $reason WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$reason", reason);
        cmd.Parameters.AddWithValue("$uuid", uuid);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<Sample>> ListNotExportedAsync(uint limit, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM samples WHERE export_state IN ('pending', 'failed') ORDER BY received_at, uuid LIMIT $limit;";
        cmd.Parameters.AddWithValue("$limit", (long)limit);
        return await ReadSamplesAsync(cmd, ct);
    }

    // estado de exportacion de una muestra; null si no existe. Para diagnostico y tests.
    public async Task<(SampleExportState State, string? Error)?> GetExportStateAsync(string uuid, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT export_state, export_error FROM samples WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$uuid", uuid);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var state = reader.GetString(0) switch
        {
            "exported" => SampleExportState.Exported,
            "failed" => SampleExportState.Failed,
            _ => SampleExportState.Pending,
        };
        return (state, reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    public async Task MarkFolderStateAsync(string uuid, SampleFolderState state, string? error = null, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE samples SET folder_state = $state, folder_error = $error, folder_written_at = $at WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$state", SqliteDatabase.DbValue(FolderText(state)));
        cmd.Parameters.AddWithValue("$error", SqliteDatabase.DbValue(state == SampleFolderState.Failed ? error : null));
        cmd.Parameters.AddWithValue("$at", SqliteDatabase.DbValue(
            state == SampleFolderState.Written ? SqliteDatabase.ToMs(DateTimeOffset.UtcNow) : null));
        cmd.Parameters.AddWithValue("$uuid", uuid);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<string>> ListAwaitingFolderAsync(string serial, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT uuid FROM samples
            WHERE serial = $serial AND folder_state IN ('waiting', 'failed')
            ORDER BY received_at, uuid;
            """;
        cmd.Parameters.AddWithValue("$serial", serial);
        var list = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(reader.GetString(0));
        return list;
    }

    public async Task<IReadOnlyDictionary<string, int>> CountAwaitingFolderAsync(CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT serial, COUNT(*) FROM samples WHERE folder_state IN ('waiting', 'failed') GROUP BY serial;";
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) counts[reader.GetString(0)] = (int)reader.GetInt64(1);
        return counts;
    }

    // estado de la carpeta destino de una muestra; null si no existe. Para diagnostico y tests.
    public async Task<(SampleFolderState State, string? Error)?> GetFolderStateAsync(string uuid, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_state, folder_error FROM samples WHERE uuid = $uuid;";
        cmd.Parameters.AddWithValue("$uuid", uuid);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var state = (reader.IsDBNull(0) ? null : reader.GetString(0)) switch
        {
            "waiting" => SampleFolderState.Waiting,
            "written" => SampleFolderState.Written,
            "failed" => SampleFolderState.Failed,
            _ => SampleFolderState.None,
        };
        return (state, reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    // como queda escrito el estado de la carpeta destino en su columna; null = sin estado
    private static string? FolderText(SampleFolderState state) => state switch
    {
        SampleFolderState.Waiting => "waiting",
        SampleFolderState.Written => "written",
        SampleFolderState.Failed => "failed",
        _ => null,
    };

    private static string BuildWhere(SampleQueryFilters f, SqliteCommand cmd)
    {
        var parts = new List<string>();
        // "contiene", sin distinguir mayusculas: antes habia que escribir el valor exacto
        Contains("serial", "$fSerial", f.Serial);
        Contains("program", "$fProgram", f.Program);
        Contains("operator", "$fOperator", f.Operator);
        if (!string.IsNullOrEmpty(f.AnalyzerType)) { parts.Add("analyzer_type = $fType"); cmd.Parameters.AddWithValue("$fType", f.AnalyzerType); }
        if (f.From is { } from) { parts.Add("received_at >= $fFrom"); cmd.Parameters.AddWithValue("$fFrom", SqliteDatabase.ToMs(from)); }
        if (f.To is { } to) { parts.Add("received_at <= $fTo"); cmd.Parameters.AddWithValue("$fTo", SqliteDatabase.ToMs(to)); }
        return parts.Count == 0 ? "" : "WHERE " + string.Join(" AND ", parts);

        void Contains(string column, string name, string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            // % y _ son comodines de LIKE: se escapan para buscarlos como texto
            var escaped = text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            parts.Add($"{column} LIKE {name} ESCAPE '\\'");
            cmd.Parameters.AddWithValue(name, $"%{escaped}%");
        }
    }

    // la columna sale de una lista fija, nunca de un texto que mande el cliente
    private static string OrderBy(SampleQueryFilters f)
    {
        var dir = f.Descending ? "DESC" : "ASC";
        var column = f.SortBy switch
        {
            SampleSort.Serial => "serial",
            SampleSort.AnalyzerType => "analyzer_type",
            SampleSort.SampleIdentifier => "sample_identifier",
            SampleSort.Operator => "operator",
            SampleSort.Program => "program",
            _ => null,
        };
        return column is null
            ? $"received_at {dir}, uuid"
            : $"{column} COLLATE NOCASE {dir}, received_at DESC, uuid";
    }

    private static async Task<IReadOnlyList<Sample>> ReadSamplesAsync(SqliteCommand cmd, CancellationToken ct)
    {
        var list = new List<Sample>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(Parse(reader.GetString(0)));
        return list;
    }

    private static Sample Parse(string payload)
        => (JsonSerializer.Deserialize<SampleRecord>(payload, Json)
            ?? throw new InvalidOperationException("muestra guardada con contenido vacio")).ToEntity();

    // forma en que una muestra queda escrita en la base
    private sealed record SampleRecord(
        string Uuid,
        string Serial,
        string AnalyzerType,
        string SampleIdentifier,
        string? Operator,
        string? Program,
        DateTimeOffset? StartAt,
        DateTimeOffset? EndAt,
        double? Ibp,
        double? Fbp,
        double? Residue,
        double? Recovery,
        double? FbpVolume,
        bool? EndOfTest,
        ulong? AlarmBitmask,
        List<double[]> Curve,
        SortedDictionary<string, string> Extra,
        string? SourceIp,
        DateTimeOffset ReceivedAt,
        string RawJson,
        string ContentHash,
        bool IsDistillation = false,
        string RawFormat = "json",
        List<string>? Warnings = null,
        SortedDictionary<string, string>? Units = null,
        string Channel = "")
    {
        public static SampleRecord FromEntity(Sample s) => new(
            s.Uuid, s.Serial.AsString, s.AnalyzerType, s.SampleIdentifier, s.Operator, s.Program,
            s.StartAt, s.EndAt, s.Ibp, s.Fbp, s.Residue, s.Recovery, s.FbpVolume, s.EndOfTest, s.AlarmBitmask,
            s.Curve.Points.Select(p => new[] { p.PctRecovered, p.TemperatureC }).ToList(),
            new SortedDictionary<string, string>(s.Extra, StringComparer.Ordinal),
            s.SourceIp, s.ReceivedAt, s.RawJson, s.ContentHash, s.IsDistillation, s.RawFormat, s.Warnings,
            new SortedDictionary<string, string>(s.Units, StringComparer.Ordinal),
            s.Channel);

        public Sample ToEntity() => new()
        {
            Uuid = Uuid,
            Serial = AnalyzerSerial.Create(Serial),
            AnalyzerType = AnalyzerType,
            SampleIdentifier = SampleIdentifier,
            Operator = Operator,
            Program = Program,
            StartAt = StartAt,
            EndAt = EndAt,
            Ibp = Ibp,
            Fbp = Fbp,
            Residue = Residue,
            Recovery = Recovery,
            FbpVolume = FbpVolume,
            EndOfTest = EndOfTest,
            AlarmBitmask = AlarmBitmask,
            Curve = DistillationCurve.Create((Curve ?? new()).Select(p => new CurvePoint(p[0], p[1]))),
            Extra = new SortedDictionary<string, string>(Extra ?? new(), StringComparer.Ordinal),
            SourceIp = SourceIp,
            ReceivedAt = ReceivedAt,
            RawJson = RawJson ?? string.Empty,
            ContentHash = ContentHash ?? string.Empty,
            IsDistillation = IsDistillation,
            Warnings = Warnings ?? new List<string>(),
            Units = new SortedDictionary<string, string>(Units ?? new(), StringComparer.Ordinal),
            RawFormat = string.IsNullOrEmpty(RawFormat) ? "json" : RawFormat,
            Channel = Channel ?? string.Empty,
        };
    }
}
