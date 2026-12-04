using Microsoft.Data.Sqlite;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Persistence.Sqlite;

// el catalogo de equipos, en la base
public sealed class SqliteInstrumentRepository : IInstrumentRepository
{
    private const string Columns =
        "serial, analyzer_type, alias, last_ip, firmware, first_seen_at, last_seen_at, total_samples, enabled, connection, notes, poll_port, poll_interval_ms, poll_read_results, poll_ack_results";

    private readonly SqliteDatabase _db;

    public SqliteInstrumentRepository(SqliteDatabase db) => _db = db;

    // crea el equipo si no existe. Si existe, solo actualiza los datos de contacto:
    // no pisa el alias, el habilitado ni la conexion que alguien cargo a mano.
    public async Task UpsertOnContactAsync(Instrument instrument, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO instruments ({Columns})
            VALUES ($serial, $type, $alias, $ip, $fw, $first, $last, $total, $enabled, $conn, $notes, $pport, $pint, $pread, $pack)
            ON CONFLICT (serial) DO UPDATE SET
                last_ip      = COALESCE(excluded.last_ip, instruments.last_ip),
                firmware     = COALESCE(excluded.firmware, instruments.firmware),
                last_seen_at = excluded.last_seen_at;
            """;
        Bind(cmd, instrument);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveAsync(Instrument instrument, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"""
            INSERT INTO instruments ({Columns})
            VALUES ($serial, $type, $alias, $ip, $fw, $first, $last, $total, $enabled, $conn, $notes, $pport, $pint, $pread, $pack)
            ON CONFLICT (serial) DO UPDATE SET
                analyzer_type = excluded.analyzer_type,
                alias         = excluded.alias,
                last_ip       = excluded.last_ip,
                firmware      = excluded.firmware,
                last_seen_at  = excluded.last_seen_at,
                enabled       = excluded.enabled,
                connection    = excluded.connection,
                notes         = excluded.notes,
                poll_port          = excluded.poll_port,
                poll_interval_ms   = excluded.poll_interval_ms,
                poll_read_results  = excluded.poll_read_results,
                poll_ack_results   = excluded.poll_ack_results;
            """;
        Bind(cmd, instrument);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<Instrument?> FindBySerialAsync(string serial, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM instruments WHERE serial = $serial;";
        cmd.Parameters.AddWithValue("$serial", serial);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? Read(reader) : null;
    }

    public async Task UpdateAliasAsync(string serial, string? alias, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE instruments SET alias = $alias WHERE serial = $serial;";
        cmd.Parameters.AddWithValue("$alias", SqliteDatabase.DbValue(string.IsNullOrWhiteSpace(alias) ? null : alias.Trim()));
        cmd.Parameters.AddWithValue("$serial", serial);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            throw new InstrumentNotFoundException(serial);
    }

    public async Task<IReadOnlyList<Instrument>> ListAllAsync(CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT {Columns} FROM instruments ORDER BY serial;";
        var list = new List<Instrument>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) list.Add(Read(reader));
        return list;
    }

    public async Task IncrementSampleCountAsync(string serial, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE instruments SET total_samples = total_samples + 1 WHERE serial = $serial;";
        cmd.Parameters.AddWithValue("$serial", serial);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecountSamplesAsync(string serial, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE instruments
            SET total_samples = (SELECT COUNT(*) FROM samples WHERE samples.serial = $serial)
            WHERE serial = $serial;
            """;
        cmd.Parameters.AddWithValue("$serial", serial);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteAsync(string serial, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM instruments WHERE serial = $serial;";
        cmd.Parameters.AddWithValue("$serial", serial);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> TouchByIpAsync(string ip, DateTimeOffset now, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE instruments SET last_seen_at = $now WHERE last_ip = $ip;";
        cmd.Parameters.AddWithValue("$now", SqliteDatabase.ToMs(now));
        cmd.Parameters.AddWithValue("$ip", ip);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    // copia a la base los equipos de un instruments.json viejo. Solo agrega los
    // que no esten; devuelve cuantos agrego.
    public async Task<int> ImportMissingAsync(IEnumerable<Instrument> instruments, CancellationToken ct = default)
    {
        var added = 0;
        foreach (var instrument in instruments)
        {
            if (await FindBySerialAsync(instrument.Serial.AsString, ct) is not null) continue;
            await SaveAsync(instrument, ct);
            await using var conn = _db.Connect();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE instruments SET total_samples = $total WHERE serial = $serial;";
            cmd.Parameters.AddWithValue("$total", (long)instrument.TotalSamples);
            cmd.Parameters.AddWithValue("$serial", instrument.Serial.AsString);
            await cmd.ExecuteNonQueryAsync(ct);
            added++;
        }
        return added;
    }

    private static void Bind(SqliteCommand cmd, Instrument i)
    {
        cmd.Parameters.AddWithValue("$serial", i.Serial.AsString);
        cmd.Parameters.AddWithValue("$type", i.AnalyzerType);
        cmd.Parameters.AddWithValue("$alias", SqliteDatabase.DbValue(i.Alias));
        cmd.Parameters.AddWithValue("$ip", SqliteDatabase.DbValue(i.LastIp));
        cmd.Parameters.AddWithValue("$fw", SqliteDatabase.DbValue(i.Firmware));
        cmd.Parameters.AddWithValue("$first", SqliteDatabase.ToMs(i.FirstSeenAt));
        cmd.Parameters.AddWithValue("$last", SqliteDatabase.ToMs(i.LastSeenAt));
        cmd.Parameters.AddWithValue("$total", (long)i.TotalSamples);
        cmd.Parameters.AddWithValue("$enabled", i.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$conn", ConnectionText(i.Connection));
        cmd.Parameters.AddWithValue("$notes", SqliteDatabase.DbValue(i.Notes));
        cmd.Parameters.AddWithValue("$pport", i.PollPort);
        cmd.Parameters.AddWithValue("$pint", i.PollIntervalMs);
        cmd.Parameters.AddWithValue("$pread", i.PollReadResults ? 1 : 0);
        cmd.Parameters.AddWithValue("$pack", i.PollAckResults ? 1 : 0);
    }

    private static Instrument Read(SqliteDataReader r) => new(
        serial: AnalyzerSerial.Create(r.GetString(0)),
        analyzerType: r.GetString(1),
        lastIp: r.IsDBNull(3) ? null : r.GetString(3),
        firmware: r.IsDBNull(4) ? null : r.GetString(4),
        firstSeenAt: SqliteDatabase.FromMs(r.GetInt64(5)),
        lastSeenAt: SqliteDatabase.FromMs(r.GetInt64(6)),
        alias: r.IsDBNull(2) ? null : r.GetString(2),
        totalSamples: (ulong)r.GetInt64(7),
        enabled: r.GetInt64(8) != 0)
    {
        Connection = ParseConnection(r.GetString(9)),
        Notes = r.IsDBNull(10) ? null : r.GetString(10),
        PollPort = r.GetInt32(11),
        PollIntervalMs = r.GetInt32(12),
        PollReadResults = r.GetInt64(13) != 0,
        PollAckResults = r.GetInt64(14) != 0,
    };

    private static string ConnectionText(InstrumentConnection c) => c switch
    {
        InstrumentConnection.Print => "print",
        InstrumentConnection.Poll => "poll",
        _ => "lims_ethernet",
    };

    private static InstrumentConnection ParseConnection(string s) => s switch
    {
        "print" => InstrumentConnection.Print,
        "poll" => InstrumentConnection.Poll,
        _ => InstrumentConnection.LimsEthernet,
    };
}
