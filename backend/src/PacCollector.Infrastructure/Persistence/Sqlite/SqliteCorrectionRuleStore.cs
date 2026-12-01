using System.Text.Json;
using System.Text.Json.Serialization;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Persistence.Sqlite;

// Las reglas de correccion, guardadas en la base. Cada guardado agrega una fila:
// nunca se pisa una version anterior. Las vigentes se tienen ademas en memoria,
// porque se consultan por cada muestra que llega.
public sealed class SqliteCorrectionRuleStore : ICorrectionRuleStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly SqliteDatabase _db;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private Dictionary<string, CorrectionRuleSet> _current;

    public SqliteCorrectionRuleStore(SqliteDatabase db, TimeProvider? time = null)
    {
        _db = db;
        _time = time ?? TimeProvider.System;
        _current = LoadCurrent();
    }

    public CorrectionRuleSet? Current(string analyzerType)
    {
        lock (_gate) return _current.GetValueOrDefault(analyzerType);
    }

    public IReadOnlyList<CorrectionRuleSet> ListCurrent()
    {
        lock (_gate) return _current.Values.OrderBy(r => r.AnalyzerType, StringComparer.Ordinal).ToList();
    }

    public async Task<CorrectionRuleSet> SaveAsync(CorrectionRuleSet rules, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await using var next = conn.CreateCommand();
        next.Transaction = tx;
        next.CommandText = "SELECT COALESCE(MAX(version), 0) + 1 FROM correction_rule_sets WHERE analyzer_type = $type;";
        next.Parameters.AddWithValue("$type", rules.AnalyzerType);
        var version = (int)(long)(await next.ExecuteScalarAsync(ct) ?? 1L);

        var saved = rules with { Version = version, SavedAt = _time.GetUtcNow() };

        await using var insert = conn.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO correction_rule_sets (analyzer_type, version, saved_at, payload)
            VALUES ($type, $version, $at, $payload);
            """;
        insert.Parameters.AddWithValue("$type", saved.AnalyzerType);
        insert.Parameters.AddWithValue("$version", version);
        insert.Parameters.AddWithValue("$at", SqliteDatabase.ToMs(saved.SavedAt));
        insert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(saved, Json));
        await insert.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);

        lock (_gate)
        {
            // se reemplaza el diccionario entero: quien lo estaba leyendo sigue con el anterior
            _current = new Dictionary<string, CorrectionRuleSet>(_current, StringComparer.OrdinalIgnoreCase)
            {
                [saved.AnalyzerType] = saved,
            };
        }
        return saved;
    }

    public async Task<IReadOnlyList<CorrectionRuleSet>> HistoryAsync(string analyzerType, CancellationToken ct = default)
    {
        await using var conn = _db.Connect();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload FROM correction_rule_sets WHERE analyzer_type = $type ORDER BY version DESC;";
        cmd.Parameters.AddWithValue("$type", analyzerType);
        var list = new List<CorrectionRuleSet>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            list.Add(Parse(reader.GetString(0)));
        return list;
    }

    private Dictionary<string, CorrectionRuleSet> LoadCurrent()
    {
        var current = new Dictionary<string, CorrectionRuleSet>(StringComparer.OrdinalIgnoreCase);
        using var conn = _db.Connect();
        using var cmd = conn.CreateCommand();
        // de cada tipo de equipo, la version mas alta
        cmd.CommandText = """
            SELECT r.payload FROM correction_rule_sets r
            WHERE r.version = (SELECT MAX(version) FROM correction_rule_sets WHERE analyzer_type = r.analyzer_type);
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var rules = Parse(reader.GetString(0));
            current[rules.AnalyzerType] = rules;
        }
        return current;
    }

    private static CorrectionRuleSet Parse(string payload)
        => JsonSerializer.Deserialize<CorrectionRuleSet>(payload, Json)
           ?? throw new InvalidOperationException("reglas de corrección guardadas con contenido vacío");
}
