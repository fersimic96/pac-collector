using Microsoft.Data.Sqlite;

namespace PacCollector.Infrastructure.Persistence.Sqlite;

// la base de datos del programa: un archivo SQLite en la carpeta de datos.
// Guarda los mensajes originales, las muestras y el catalogo de equipos.
//
// Cada operacion abre su propia conexion (SQLite las reutiliza por debajo), asi
// que esta clase se puede compartir entre hilos sin candados propios.
public sealed class SqliteDatabase
{
    // numero de version del esquema. Al cambiar las tablas, sumar un paso en Migrate.
    //
    // Excepcion: una columna nueva con valor de fabrica, que una version anterior del
    // programa puede ignorar sin romperse, NO sube el numero (ver AddColumnIfMissing).
    // Subirlo hace que la version anterior se niegue a abrir la base, y volver atras
    // obligaria a restaurar un respaldo y perder las muestras recibidas desde entonces.
    private const int SchemaVersion = 4;

    private readonly string _connectionString;

    public string Path { get; }

    private SqliteDatabase(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
            ForeignKeys = true,
            DefaultTimeout = 30,
        }.ToString();
    }

    // abre (o crea) la base y deja las tablas al dia
    public static SqliteDatabase Open(string path)
    {
        var dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var db = new SqliteDatabase(path);
        using var conn = db.Connect();
        // WAL: se puede leer mientras se escribe. synchronous=FULL: cada escritura
        // confirmada esta en el disco, que es lo que permite confirmarle al equipo.
        Execute(conn, "PRAGMA journal_mode=WAL;");
        Migrate(conn);
        return db;
    }

    public SqliteConnection Connect()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        Execute(conn, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=30000;");
        return conn;
    }

    private static void Migrate(SqliteConnection conn)
    {
        long current;
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            current = (long)(cmd.ExecuteScalar() ?? 0L);
        }

        if (current > SchemaVersion)
            throw new InvalidOperationException(
                $"la base de datos es de una version mas nueva ({current}) que la que entiende este programa ({SchemaVersion})");

        if (current < 1)
        {
            using var tx = conn.BeginTransaction();
            Execute(conn, """
                CREATE TABLE raw_messages (
                    id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    received_at   INTEGER NOT NULL,          -- milisegundos Unix, UTC
                    channel       TEXT    NOT NULL,          -- lims | print
                    source_ip     TEXT,
                    content_hash  TEXT    NOT NULL,
                    bytes         BLOB    NOT NULL,          -- el mensaje tal como llego
                    status        TEXT    NOT NULL,
                    reason        TEXT,
                    sample_uuid   TEXT
                );
                CREATE INDEX ix_raw_messages_status ON raw_messages (status, id);

                CREATE TABLE samples (
                    uuid              TEXT PRIMARY KEY,
                    serial            TEXT    NOT NULL,
                    analyzer_type     TEXT    NOT NULL,
                    sample_identifier TEXT    NOT NULL,
                    program           TEXT,
                    operator          TEXT,
                    start_at          INTEGER,               -- milisegundos Unix, UTC
                    received_at       INTEGER NOT NULL,      -- milisegundos Unix, UTC
                    content_hash      TEXT    NOT NULL,
                    export_state      TEXT    NOT NULL,      -- pending | exported | failed
                    export_error      TEXT,
                    exported_at       INTEGER,
                    payload           TEXT    NOT NULL       -- la muestra completa, en JSON
                );
                CREATE INDEX ix_samples_received ON samples (received_at DESC);
                CREATE INDEX ix_samples_content  ON samples (serial, content_hash);
                CREATE INDEX ix_samples_run      ON samples (serial, sample_identifier, start_at);
                CREATE INDEX ix_samples_export   ON samples (export_state, received_at);

                CREATE TABLE instruments (
                    serial         TEXT PRIMARY KEY,
                    analyzer_type  TEXT    NOT NULL,
                    alias          TEXT,
                    last_ip        TEXT,
                    firmware       TEXT,
                    first_seen_at  INTEGER NOT NULL,
                    last_seen_at   INTEGER NOT NULL,
                    total_samples  INTEGER NOT NULL DEFAULT 0,
                    enabled        INTEGER NOT NULL DEFAULT 1,
                    connection     TEXT    NOT NULL DEFAULT 'lims_ethernet',
                    notes          TEXT
                );
                CREATE INDEX ix_instruments_ip ON instruments (last_ip);
                """, tx);
            Execute(conn, "PRAGMA user_version = 1;", tx);
            tx.Commit();
        }

        // version 2: datos de la conexion por consulta en el catalogo
        if (current < 2)
        {
            using var tx = conn.BeginTransaction();
            Execute(conn, """
                ALTER TABLE instruments ADD COLUMN poll_port          INTEGER NOT NULL DEFAULT 8825;
                ALTER TABLE instruments ADD COLUMN poll_interval_ms   INTEGER NOT NULL DEFAULT 1000;
                ALTER TABLE instruments ADD COLUMN poll_read_results  INTEGER NOT NULL DEFAULT 0;
                """, tx);
            Execute(conn, "PRAGMA user_version = 2;", tx);
            tx.Commit();
        }

        // version 3: la tabla de reglas de correccion y, en cada muestra, la columna
        // correction_status. La correccion de valores se saco del programa (quedo en la
        // rama caso-de-uso-correcciones-optifuel): el programa ya no lee ni escribe estos
        // datos. El paso se conserva para que la base siga siendo la version 3 y las
        // bases que ya existen se abran sin cambios.
        if (current < 3)
        {
            using var tx = conn.BeginTransaction();
            Execute(conn, """
                CREATE TABLE correction_rule_sets (
                    id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    analyzer_type TEXT    NOT NULL,
                    version       INTEGER NOT NULL,
                    saved_at      INTEGER NOT NULL,          -- milisegundos Unix, UTC
                    payload       TEXT    NOT NULL           -- el conjunto de reglas, en JSON
                );
                CREATE UNIQUE INDEX ix_correction_rule_sets ON correction_rule_sets (analyzer_type, version);

                ALTER TABLE samples ADD COLUMN correction_status TEXT;   -- held | corrected | excluded | NULL
                CREATE INDEX ix_samples_correction ON samples (correction_status);
                """, tx);
            Execute(conn, "PRAGMA user_version = 3;", tx);
            tx.Commit();
        }

        // version 4: en cada muestra, en que quedo el archivo de la CARPETA DESTINO del
        // equipo (la que lee el LIMS). Sirve para bajar despues las muestras que llegaron
        // cuando el equipo todavia no tenia carpeta.
        //
        // Las muestras que ya estaban guardadas quedan sin estado (NULL): son anteriores y
        // no se bajan al configurar una carpeta. La excepcion son las que nunca terminaron
        // de exportarse (pending o failed): esas siguen pendientes, y quedan en espera.
        if (current < 4)
        {
            using var tx = conn.BeginTransaction();
            Execute(conn, """
                ALTER TABLE samples ADD COLUMN folder_state      TEXT;      -- waiting | written | failed | NULL
                ALTER TABLE samples ADD COLUMN folder_error      TEXT;      -- el motivo, si fallo
                ALTER TABLE samples ADD COLUMN folder_written_at INTEGER;   -- milisegundos Unix, UTC
                CREATE INDEX ix_samples_folder ON samples (serial, folder_state);

                UPDATE samples SET folder_state = 'waiting' WHERE export_state IN ('pending', 'failed');
                """, tx);
            Execute(conn, "PRAGMA user_version = 4;", tx);
            tx.Commit();
        }

        // Columnas que no suben la version (ver SchemaVersion).
        // poll_ack_results: si se le confirma al equipo cada resultado guardado.
        AddColumnIfMissing(conn, "instruments", "poll_ack_results", "INTEGER NOT NULL DEFAULT 0");
    }

    // agrega una columna si la tabla todavia no la tiene. Los nombres los pone el
    // programa, nunca vienen de afuera.
    private static void AddColumnIfMissing(SqliteConnection conn, string table, string column, string definition)
    {
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column;";
            cmd.Parameters.AddWithValue("$table", table);
            cmd.Parameters.AddWithValue("$column", column);
            if (Convert.ToInt64(cmd.ExecuteScalar()) > 0) return;
        }
        Execute(conn, $"ALTER TABLE {table} ADD COLUMN {column} {definition};");
    }

    private static void Execute(SqliteConnection conn, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    internal static long ToMs(DateTimeOffset value) => value.ToUnixTimeMilliseconds();

    internal static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);

    internal static object DbValue(object? value) => value ?? DBNull.Value;
}
