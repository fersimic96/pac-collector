using FluentAssertions;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Persistence.Sqlite;

namespace PacCollector.Infrastructure.Tests.Persistence;

// pruebas contra una base SQLite real, en una carpeta temporal
public class SqliteStoresTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    private static Sample NewSample(string uuid, string serial = "2125", string sampleId = "29",
        DateTimeOffset? startAt = null, DateTimeOffset? receivedAt = null, string hash = "h1") => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create(serial),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = sampleId,
        Operator = "LUCAS",
        Program = "D86",
        StartAt = startAt,
        Ibp = 142.7,
        Fbp = 366.9,
        EndOfTest = true,
        AlarmBitmask = 5,
        Curve = DistillationCurve.Create(new[] { new CurvePoint(50, 232.5), new CurvePoint(10, 180.1) }),
        Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["Residue"] = "1.2" },
        SourceIp = "192.168.1.20",
        ReceivedAt = receivedAt ?? T0,
        RawJson = "{\"AnalyzerType\":\"OptiPMD\"}",
        ContentHash = hash,
    };

    // SQLite reutiliza conexiones: hay que soltarlas para poder borrar la carpeta temporal en Windows
    private static void Release() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

    [Fact]
    public async Task Sample_SurvivesClosingAndReopeningTheDatabase()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var start = new DateTimeOffset(2026, 11, 20, 9, 30, 0, TimeSpan.FromHours(-3));

        await new SqliteSampleRepository(SqliteDatabase.Open(path)).SaveReceivedSampleAsync(NewSample("u-1", startAt: start));

        var reopened = new SqliteSampleRepository(SqliteDatabase.Open(path));
        var back = await reopened.FindByUuidAsync("u-1");

        back.Should().NotBeNull();
        back!.Serial.AsString.Should().Be("2125");
        back.Operator.Should().Be("LUCAS");
        back.StartAt.Should().Be(start);
        back.StartAt!.Value.Offset.Should().Be(TimeSpan.FromHours(-3), "se conserva la hora local del equipo");
        back.Ibp.Should().Be(142.7);
        back.AlarmBitmask.Should().Be(5UL);
        back.Curve.Points.Select(p => p.PctRecovered).Should().Equal(10, 50);
        back.Extra["Residue"].Should().Be("1.2");
        back.RawJson.Should().Contain("OptiPMD");
        back.ContentHash.Should().Be("h1");
        Release();
    }

    [Fact]
    public async Task Duplicates_AreFoundByContentAndByRun()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        var start = T0.AddHours(-1);
        await repo.SaveReceivedSampleAsync(NewSample("u-1", startAt: start, hash: "abc"));

        (await repo.ExistsWithContentAsync("2125", "abc")).Should().BeTrue();
        (await repo.ExistsWithContentAsync("2125", "otro")).Should().BeFalse();
        (await repo.ExistsWithContentAsync("9999", "abc")).Should().BeFalse();
        (await repo.ExistsForRunAsync("2125", "29", start)).Should().BeTrue();
        (await repo.ExistsForRunAsync("2125", "29", start.AddSeconds(1))).Should().BeFalse();
        (await repo.ExistsForRunAsync("2125", "30", start)).Should().BeFalse();
        Release();
    }

    [Fact]
    public async Task SavingTheSameUuidTwice_Fails()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        await repo.SaveReceivedSampleAsync(NewSample("u-1"));

        var act = () => repo.SaveReceivedSampleAsync(NewSample("u-1"));

        await act.Should().ThrowAsync<Microsoft.Data.Sqlite.SqliteException>();
        Release();
    }

    [Fact]
    public async Task List_FiltersPaginatesAndOrdersNewestFirst()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        for (var i = 0; i < 5; i++)
            await repo.SaveReceivedSampleAsync(NewSample($"a-{i}", receivedAt: T0.AddMinutes(i), hash: $"a{i}"));
        await repo.SaveReceivedSampleAsync(NewSample("b-0", serial: "8076", receivedAt: T0.AddMinutes(10), hash: "b0"));

        var page = await repo.ListPaginatedAsync(new SampleQueryFilters(Serial: "2125"), offset: 1, limit: 2);

        page.Select(s => s.Uuid).Should().Equal("a-3", "a-2");
        (await repo.CountAsync(new SampleQueryFilters(Serial: "2125"))).Should().Be(5);
        (await repo.CountAsync(new SampleQueryFilters())).Should().Be(6);
        (await repo.CountAsync(new SampleQueryFilters(From: T0.AddMinutes(4), To: T0.AddMinutes(10)))).Should().Be(2);
        (await repo.CountAsync(new SampleQueryFilters(Operator: "NADIE"))).Should().Be(0);
        (await repo.CountReceivedSinceAsync(T0.AddMinutes(3))).Should().Be(3);
        Release();
    }

    [Fact]
    public async Task ExportState_PendingThenFailedThenExported()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        await repo.SaveReceivedSampleAsync(NewSample("u-1", hash: "1"));
        await repo.SaveReceivedSampleAsync(NewSample("u-2", receivedAt: T0.AddMinutes(1), hash: "2"));

        (await repo.GetExportStateAsync("u-1"))!.Value.State.Should().Be(SampleExportState.Pending);
        (await repo.ListNotExportedAsync(10)).Select(s => s.Uuid).Should().Equal("u-1", "u-2");

        await repo.MarkExportFailedAsync("u-1", "carpeta caida");
        var failed = await repo.GetExportStateAsync("u-1");
        failed!.Value.State.Should().Be(SampleExportState.Failed);
        failed.Value.Error.Should().Be("carpeta caida");
        (await repo.ListNotExportedAsync(10)).Should().HaveCount(2, "una fallida se puede reintentar");

        await repo.MarkExportedAsync("u-1");
        (await repo.GetExportStateAsync("u-1"))!.Value.Should().Be((SampleExportState.Exported, (string?)null));
        (await repo.ListNotExportedAsync(10)).Select(s => s.Uuid).Should().Equal("u-2");
        Release();
    }

    // ── la carpeta destino de cada muestra ───────────────────────────────────

    [Fact]
    public async Task FolderState_ANewSampleWaits_UntilItIsWrittenOrFails()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        await repo.SaveReceivedSampleAsync(NewSample("u-1", hash: "1"));

        (await repo.GetFolderStateAsync("u-1"))!.Value.Should().Be((SampleFolderState.Waiting, (string?)null),
            "recien guardada todavia no se intento bajar a su carpeta");

        await repo.MarkFolderStateAsync("u-1", SampleFolderState.Failed, "carpeta caida");
        (await repo.GetFolderStateAsync("u-1"))!.Value.Should().Be((SampleFolderState.Failed, "carpeta caida"));

        await repo.MarkFolderStateAsync("u-1", SampleFolderState.Written);
        (await repo.GetFolderStateAsync("u-1"))!.Value.Should().Be((SampleFolderState.Written, (string?)null),
            "al quedar escrita se borra el motivo de la falla anterior");

        await repo.MarkFolderStateAsync("u-1", SampleFolderState.None);
        (await repo.GetFolderStateAsync("u-1"))!.Value.State.Should().Be(SampleFolderState.None);
        (await repo.GetFolderStateAsync("no-existe")).Should().BeNull();
        Release();
    }

    [Fact]
    public async Task AwaitingFolder_AreListedPerInstrument_OldestFirst_WaitingAndFailed()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        // se guardan desordenadas: el orden lo da cuando llegaron
        await repo.SaveReceivedSampleAsync(NewSample("u-3", receivedAt: T0.AddMinutes(3), hash: "3"));
        await repo.SaveReceivedSampleAsync(NewSample("u-1", receivedAt: T0.AddMinutes(1), hash: "1"));
        await repo.SaveReceivedSampleAsync(NewSample("u-2", receivedAt: T0.AddMinutes(2), hash: "2"));
        await repo.SaveReceivedSampleAsync(NewSample("u-4", receivedAt: T0.AddMinutes(4), hash: "4"));
        await repo.SaveReceivedSampleAsync(NewSample("otro-1", serial: "3145", receivedAt: T0, hash: "5"));

        await repo.MarkFolderStateAsync("u-2", SampleFolderState.Failed, "sin permiso");   // una fallida tambien espera
        await repo.MarkFolderStateAsync("u-3", SampleFolderState.Written);                 // esta ya bajo
        await repo.MarkFolderStateAsync("u-4", SampleFolderState.None);                    // esta no lleva archivo

        (await repo.ListAwaitingFolderAsync("2125")).Should().Equal("u-1", "u-2");
        (await repo.ListAwaitingFolderAsync("3145")).Should().Equal("otro-1");
        (await repo.ListAwaitingFolderAsync("9999")).Should().BeEmpty();

        var counts = await repo.CountAwaitingFolderAsync();
        counts.Should().HaveCount(2);
        counts["2125"].Should().Be(2);
        counts["3145"].Should().Be(1);
        Release();
    }

    [Fact]
    public async Task FolderState_IsKept_WhenTheSampleIsReplaced()
    {
        using var td = new TempDir();
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")));
        var sample = NewSample("u-1", hash: "1");
        await repo.SaveReceivedSampleAsync(sample);
        await repo.MarkFolderStateAsync("u-1", SampleFolderState.Written);

        // el equipo reenvia el ensayo con un dato distinto: se actualiza la muestra guardada
        await repo.ReplaceAsync(sample with { Operator = "OTRO" });

        (await repo.FindByUuidAsync("u-1"))!.Operator.Should().Be("OTRO");
        (await repo.GetFolderStateAsync("u-1"))!.Value.State.Should().Be(SampleFolderState.Written,
            "actualizar los datos no vuelve a mandar el archivo a la carpeta");
        Release();
    }

    [Fact]
    public async Task ADatabaseFromThePreviousVersion_IsUpgraded_WithoutLosingSamples()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var repo = new SqliteSampleRepository(SqliteDatabase.Open(path));
        await repo.SaveReceivedSampleAsync(NewSample("ya-exportada", hash: "1"));
        await repo.MarkExportedAsync("ya-exportada");
        await repo.SaveReceivedSampleAsync(NewSample("fallida", receivedAt: T0.AddMinutes(1), hash: "2"));
        await repo.MarkExportFailedAsync("fallida", "carpeta caida");
        await repo.SaveReceivedSampleAsync(NewSample("pendiente", receivedAt: T0.AddMinutes(2), hash: "3"));
        Release();

        // se deja la base como la dejaba la version anterior del programa (esquema 3):
        // sin las columnas de la carpeta destino
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                DROP INDEX ix_samples_folder;
                ALTER TABLE samples DROP COLUMN folder_state;
                ALTER TABLE samples DROP COLUMN folder_error;
                ALTER TABLE samples DROP COLUMN folder_written_at;
                PRAGMA user_version = 3;
                """;
            cmd.ExecuteNonQuery();
        }
        Release();

        var upgraded = new SqliteSampleRepository(SqliteDatabase.Open(path));

        (await upgraded.CountAsync(new SampleQueryFilters())).Should().Be(3UL, "no se pierde ninguna muestra");
        (await upgraded.FindByUuidAsync("ya-exportada"))!.Operator.Should().Be("LUCAS");
        (await upgraded.GetFolderStateAsync("ya-exportada"))!.Value.State.Should().Be(SampleFolderState.None,
            "las muestras anteriores no se bajan al configurar una carpeta");
        (await upgraded.GetFolderStateAsync("fallida"))!.Value.State.Should().Be(SampleFolderState.Waiting,
            "una que nunca termino de exportarse sigue pendiente");
        (await upgraded.GetFolderStateAsync("pendiente"))!.Value.State.Should().Be(SampleFolderState.Waiting);
        (await upgraded.ListAwaitingFolderAsync("2125")).Should().Equal("fallida", "pendiente");

        // y sigue funcionando: una muestra nueva entra y queda en espera
        await upgraded.SaveReceivedSampleAsync(NewSample("nueva", receivedAt: T0.AddMinutes(3), hash: "4"));
        (await upgraded.GetFolderStateAsync("nueva"))!.Value.State.Should().Be(SampleFolderState.Waiting);
        Release();
    }

    [Fact]
    public void ADatabaseFromANewerVersion_IsNotOpened()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        SqliteDatabase.Open(path);
        Release();
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99;";
            cmd.ExecuteNonQuery();
        }
        Release();

        var open = () => SqliteDatabase.Open(path);

        open.Should().Throw<InvalidOperationException>().WithMessage("*version mas nueva*");
        Release();
    }

    [Fact]
    public async Task RawMessage_KeepsTheExactBytes_AndItsStatus()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var store = new SqliteRawMessageStore(SqliteDatabase.Open(path));
        var bytes = new byte[] { 0x7B, 0x00, 0xFF, 0x10, 0x7D };

        var id = await store.StoreAsync(RawMessageChannel.Lims, bytes, "hash-1", "192.168.1.20", T0);
        var id2 = await store.StoreAsync(RawMessageChannel.Print, new byte[] { 1 }, "hash-2", null, T0.AddSeconds(1));
        await store.MarkAsync(id, RawMessageStatus.ParseFailed, "falta DataDictionary");

        var reopened = new SqliteRawMessageStore(SqliteDatabase.Open(path));
        (await reopened.GetBytesAsync(id))!.Value.ToArray().Should().Equal(bytes);
        (await reopened.GetBytesAsync(9999)).Should().BeNull();

        var all = await reopened.ListRecentAsync(10);
        all.Select(m => m.Id).Should().Equal(id2, id);
        all[1].Status.Should().Be(RawMessageStatus.ParseFailed);
        all[1].Reason.Should().Be("falta DataDictionary");
        all[1].SourceIp.Should().Be("192.168.1.20");
        all[1].Bytes.Should().Be(5);
        all[0].Channel.Should().Be(RawMessageChannel.Print);
        all[0].Status.Should().Be(RawMessageStatus.Received);

        (await reopened.ListRecentAsync(10, RawMessageStatus.ParseFailed)).Should().ContainSingle();
        Release();
    }

    [Fact]
    public async Task Instrument_ContactDoesNotOverwriteCatalogData()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var repo = new SqliteInstrumentRepository(SqliteDatabase.Open(path));

        var discovered = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "192.168.1.20", T0);
        await repo.UpsertOnContactAsync(discovered);

        // alguien lo edita a mano
        var edited = (await repo.FindBySerialAsync("2125"))!;
        edited.SetAlias("PMD del laboratorio");
        edited.Enabled = false;
        edited.Connection = InstrumentConnection.Print;
        edited.Notes = "Sala 2";
        await repo.SaveAsync(edited);

        // despues el equipo vuelve a mandar algo: llega un objeto "recien descubierto"
        var again = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "192.168.1.99", T0.AddHours(1));
        await repo.UpsertOnContactAsync(again);

        var final = (await new SqliteInstrumentRepository(SqliteDatabase.Open(path)).FindBySerialAsync("2125"))!;
        final.Alias.Should().Be("PMD del laboratorio");
        final.Enabled.Should().BeFalse();
        final.Connection.Should().Be(InstrumentConnection.Print);
        final.Notes.Should().Be("Sala 2");
        final.LastIp.Should().Be("192.168.1.99");
        final.LastSeenAt.Should().Be(T0.AddHours(1));
        final.FirstSeenAt.Should().Be(T0);
        Release();
    }

    [Fact]
    public async Task Instrument_CountAliasAndTouchByIp()
    {
        using var td = new TempDir();
        var repo = new SqliteInstrumentRepository(SqliteDatabase.Open(td.File("pac.db")));
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "192.168.1.20", T0));
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("8076"), "OptiFZP", "192.168.1.21", T0));

        await repo.IncrementSampleCountAsync("2125");
        await repo.IncrementSampleCountAsync("2125");
        await repo.UpdateAliasAsync("8076", "  FZP  ");
        (await repo.TouchByIpAsync("192.168.1.21", T0.AddMinutes(5))).Should().Be(1);
        (await repo.TouchByIpAsync("10.9.9.9", T0.AddMinutes(5))).Should().Be(0);

        var all = await repo.ListAllAsync();
        all.Select(i => i.Serial.AsString).Should().Equal("2125", "8076");
        all[0].TotalSamples.Should().Be(2);
        all[0].LastSeenAt.Should().Be(T0);
        all[1].Alias.Should().Be("FZP");
        all[1].LastSeenAt.Should().Be(T0.AddMinutes(5));

        var act = () => repo.UpdateAliasAsync("no-existe", "x");
        await act.Should().ThrowAsync<InstrumentNotFoundException>();
        Release();
    }

    [Fact]
    public async Task ImportMissing_AddsOnlyTheOnesNotInTheCatalog_AndKeepsTheirCounts()
    {
        using var td = new TempDir();
        var repo = new SqliteInstrumentRepository(SqliteDatabase.Open(td.File("pac.db")));
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", null, T0));

        var old = new[]
        {
            new Instrument(AnalyzerSerial.Create("2125"), "OptiPMD", null, null, T0, T0, "viejo", 9, true),
            new Instrument(AnalyzerSerial.Create("8035"), "OptiCPP", "192.168.1.30", null, T0, T0, "CPP", 41, true),
        };

        (await repo.ImportMissingAsync(old)).Should().Be(1);
        (await repo.ImportMissingAsync(old)).Should().Be(0, "la segunda vez no agrega nada");

        var cpp = (await repo.FindBySerialAsync("8035"))!;
        cpp.Alias.Should().Be("CPP");
        cpp.TotalSamples.Should().Be(41);
        (await repo.FindBySerialAsync("2125"))!.Alias.Should().BeNull("el que ya estaba no se pisa");
        Release();
    }

    [Fact]
    public async Task Instrument_TheConfirmationSwitch_IsStored_AndIsOffByDefault()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var repo = new SqliteInstrumentRepository(SqliteDatabase.Open(path));
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("100164"), "OptiFlash", "192.168.1.111", T0));

        var found = (await repo.FindBySerialAsync("100164"))!;
        found.PollAckResults.Should().BeFalse("confirmarle resultados al equipo viene apagado");

        found.PollAckResults = true;
        await repo.SaveAsync(found);
        // el equipo vuelve a dar señales: no apaga lo que alguien encendio
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("100164"), "OptiFlash", "192.168.1.111", T0.AddHours(1)));
        Release();

        (await new SqliteInstrumentRepository(SqliteDatabase.Open(path)).FindBySerialAsync("100164"))!.PollAckResults.Should().BeTrue();
        Release();
    }

    [Fact]
    public async Task ADatabaseWithoutTheConfirmationColumn_GetsIt_AndKeepsItsVersionNumber()
    {
        // La columna nueva no sube el numero de version: la version anterior del programa
        // (la probada en el laboratorio el 3/12/2026) tiene que poder seguir abriendo la base.
        using var td = new TempDir();
        var path = td.File("pac.db");
        var repo = new SqliteInstrumentRepository(SqliteDatabase.Open(path));
        await repo.UpsertOnContactAsync(Instrument.NewDiscovered(AnalyzerSerial.Create("100164"), "OptiFlash", "192.168.1.111", T0));
        Release();

        long VersionOf()
        {
            using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            return (long)cmd.ExecuteScalar()!;
        }
        var version = VersionOf();

        // se deja la base como la tiene la version anterior: sin la columna
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "ALTER TABLE instruments DROP COLUMN poll_ack_results;";
            cmd.ExecuteNonQuery();
        }
        Release();

        var upgraded = new SqliteInstrumentRepository(SqliteDatabase.Open(path));

        var found = (await upgraded.FindBySerialAsync("100164"))!;
        found.PollAckResults.Should().BeFalse();
        found.LastIp.Should().Be("192.168.1.111", "el equipo que ya estaba cargado no se pierde");
        Release();
        VersionOf().Should().Be(version, "una columna que la version anterior puede ignorar no cambia el numero");

        // la version anterior escribe sin nombrar la columna: tiene que seguir pudiendo
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO instruments (serial, analyzer_type, first_seen_at, last_seen_at, total_samples, enabled, connection, poll_port, poll_interval_ms, poll_read_results)
                VALUES ('05594', 'OptiDist', 0, 0, 0, 1, 'poll', 8825, 1000, 1);
                """;
            cmd.ExecuteNonQuery();
        }
        Release();
        (await new SqliteInstrumentRepository(SqliteDatabase.Open(path)).FindBySerialAsync("05594"))!.PollAckResults.Should().BeFalse();
        Release();
    }
}
