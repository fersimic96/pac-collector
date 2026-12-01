using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Filesystem;
using PacCollector.Infrastructure.Hotfolder;
using PacCollector.Infrastructure.Network.Poll;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Persistence.Sqlite;
using PacCollector.Infrastructure.Plugins;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Tests;

// Arreglos que salieron de la prueba con equipos reales del 27/11/2026
// (seccion A de Planificaciones.md):
//   A1  el mismo OptiDist figuraba con dos numeros de serie (15003 y 215003)
//   A2  la hora de los ensayos del OptiDist por consulta quedaba corrida 3 horas
//   A3  un ensayo de destilacion sin curva no avisaba
//   A4  numeros con decimales de mas (97.21900000000001)
//   A5  el mismo ensayo podia entrar dos veces, por impresion y por consulta
//   A6  un valor con coma corria las columnas de master.csv
// y la funcion que corrige las muestras que ya estaban guardadas.
public class LabSessionFixesTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);

    private static string FixtureText(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static byte[] FixtureBytes(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string Hash(byte[] raw) => Convert.ToHexStringLower(SHA256.HashData(raw));

    // el informe impreso real de un OptiDist. Su encabezado dice "OptiDist 215003LB_706_OPTIDIST"
    private const string PrintFixture = "optidist2_print_215003.bin";

    // el mismo ensayo que el informe impreso (misma serie, identificador y hora de
    // inicio), como lo entrega el equipo cuando se le pregunta
    private static byte[] PollResultOfThePrintedRun() => Encoding.UTF8.GetBytes(
        FixtureText("optidist-result.xml")
            .Replace("<chSerialNumber>00001</chSerialNumber>", "<chSerialNumber>15003</chSerialNumber>")
            .Replace("<chSampleNo>TemplateResult</chSampleNo>", "<chSampleNo>D7</chSampleNo>")
            .Replace("<tTimeAtStart>1290708141</tTimeAtStart>", "<tTimeAtStart>1776989965</tTimeAtStart>")   // 24/04/2026 00:19:25
            .Replace("<tTimeAtEnd>1290710304</tTimeAtEnd>", "<tTimeAtEnd>1776992128</tTimeAtEnd>"));

    private static ConfigurablePrintPlugin OptiDistPrintPlugin()
        => new(PrintPluginSpecLoader.LoadAll().Single(s => s.Id == "optidist2-print-builtin"));

    // ── A1: numero de serie y tipo del OptiDist ─────────────────────────────

    [Fact]
    public void A1_TheRealReport_GivesTheSerialTheInstrumentReports()
    {
        var sample = OptiDistPrintPlugin().ParsePrintMessage(FixtureBytes(PrintFixture), "192.168.1.113", T0);

        sample.Serial.AsString.Should().Be("15003", "el 2 de \"215003\" es del modelo (OptiDist 2); el equipo informa 15003");
        sample.AnalyzerType.Should().Be("OptiDist", "por impresion y por consulta es el mismo tipo de equipo");
    }

    [Theory]
    [InlineData("215003LB_706", "15003")]   // modelo 2 + serie
    [InlineData("205593LB_702", "05593")]   // el otro OptiDist del laboratorio
    [InlineData("05593LB_702", "05593")]    // sin el digito del modelo
    [InlineData("21500LB_700", "21500")]    // una serie que empieza con 2, sin digito de modelo
    public void A1_TheSerialIsTheFiveDigitsAfterTheModel(string header, string expectedSerial)
    {
        var report = Encoding.Latin1.GetString(FixtureBytes(PrintFixture)).Replace("215003LB_706", header);

        var sample = OptiDistPrintPlugin().ParsePrintMessage(Encoding.Latin1.GetBytes(report), null, T0);

        sample.Serial.AsString.Should().Be(expectedSerial);
    }

    [Fact]
    public void A1_AHeaderWithoutAFiveDigitSerial_IsRejected_NotGuessed()
    {
        var report = Encoding.Latin1.GetString(FixtureBytes(PrintFixture)).Replace("215003LB_706", "2150031LB_706");

        var act = () => OptiDistPrintPlugin().ParsePrintMessage(Encoding.Latin1.GetBytes(report), null, T0);

        act.Should().Throw<MalformedMessageException>("con mas digitos no se sabe cual es la serie: se guarda el mensaje y no se inventa");
    }

    [Fact]
    public void A1_ThereIsOneOptiDistType_NotTwo()
    {
        var types = PluginRegistryImpl.LoadBuiltin().DescribeTypes().Select(t => t.AnalyzerType).ToList();

        types.Should().Contain("OptiDist");
        types.Should().NotContain("OptiDist2");
    }

    // ── A2: la hora de los ensayos por consulta ─────────────────────────────

    [Fact]
    public void A2_TheRunTime_IsTheInstrumentsWallClock()
    {
        var result = OptiDistProtocol.ParseResult(FixtureText("optidist-result.xml"));

        // 1290708141 segundos desde 1970 en el reloj del equipo = 25/11/2010 18:02:21
        result.StartAt!.Value.DateTime.Should().Be(new DateTime(2010, 11, 25, 18, 2, 21));
        result.EndAt!.Value.DateTime.Should().Be(new DateTime(2010, 11, 25, 18, 38, 24));
        result.StartAt.Should().Be(InstrumentClock.ToInstant(new DateTime(2010, 11, 25, 18, 2, 21)));
    }

    // ── A3: destilacion sin curva ───────────────────────────────────────────

    [Fact]
    public void A3_ADistillationWithoutCurve_SaysSo()
    {
        var sample = new Sample
        {
            Serial = AnalyzerSerial.Create("15003"), AnalyzerType = "OptiDist", IsDistillation = true,
            Ibp = 134, ReceivedAt = T0,
        };

        sample.CompletenessWarnings().Should().ContainSingle().Which.Should().Contain("sin la curva ni el punto final");
        (sample with { Fbp = 359.6 }).CompletenessWarnings().Should().ContainSingle().Which.Should().EndWith("sin la curva");
    }

    [Fact]
    public void A3_ACompleteDistillation_AndOtherInstruments_HaveNoWarning()
    {
        var complete = OptiDistProtocol.ParseResult(FixtureText("optidist-result.xml")).ToSample(null, T0);
        var cloudPoint = new Sample { Serial = AnalyzerSerial.Create("8035"), AnalyzerType = "OptiCPP", ReceivedAt = T0 };

        complete.CompletenessWarnings().Should().BeEmpty();
        cloudPoint.CompletenessWarnings().Should().BeEmpty("no es un ensayo de destilación");
    }

    [Fact]
    public async Task A3_ThePrintedReport_IsStoredWithTheWarning()
    {
        var samples = new InMemorySampleRepository();
        var processing = Pipeline(samples, out _);

        (await processing.ProcessPrintMessageAsync(FixtureBytes(PrintFixture), "192.168.1.113")).Should().BeTrue();

        var stored = (await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Single();
        stored.Warnings.Should().ContainSingle().Which.Should().Contain("sin la curva");
    }

    // ── A4: decimales de mas ────────────────────────────────────────────────

    [Fact]
    public void A4_ThousandthsFromTheInstrument_HaveNoExtraDecimals()
    {
        var xml = FixtureText("optidist-result.xml")
            .Replace("<lRecovery>97300</lRecovery>", "<lRecovery>97219</lRecovery>")
            .Replace("<lFBPVapTemp>148628</lFBPVapTemp>", "<lFBPVapTemp>207230</lFBPVapTemp>");

        var result = OptiDistProtocol.ParseResult(xml);

        // multiplicando por 0,001 daban 97.21900000000001 y 207.23000000000002
        result.Recovery.Should().Be(97.219);
        result.FbpVapTemp.Should().Be(207.23);
        SampleFormatters.FormatNumber(result.Recovery!.Value).Should().Be("97.219");
        SampleFormatters.FormatNumber(result.FbpVapTemp!.Value).Should().Be("207.23");
    }

    [Fact]
    public void A4_NoCurvePoint_HasMoreThanThreeDecimals()
    {
        var result = OptiDistProtocol.ParseResult(FixtureText("optidist-result.xml"));

        result.Curve.Should().NotBeEmpty();
        foreach (var point in result.Curve)
        {
            var text = SampleFormatters.FormatNumber(point.TemperatureC);
            var decimals = text.Contains('.') ? text.Length - text.IndexOf('.') - 1 : 0;
            decimals.Should().BeLessThanOrEqualTo(3, $"el equipo manda milésimas y {text} trae más");
        }
    }

    // ── A5: el mismo ensayo por impresion y por consulta ────────────────────

    private static SampleProcessingService Pipeline(ISampleRepository samples, out IFileWriter files)
    {
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        files = Substitute.For<IFileWriter>();
        return new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), samples, Substitute.For<IInstrumentRepository>(),
            raw, files, Substitute.For<IEventBus>(), TimeProvider.System);
    }

    private static async Task<IReadOnlyList<Sample>> All(ISampleRepository samples)
        => await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 50);

    [Fact]
    public async Task A5_ResultFirst_ThenThePrintedReport_IsARepeat()
    {
        var samples = new InMemorySampleRepository();
        var processing = Pipeline(samples, out _);

        (await processing.ProcessPollResultAsync(PollResultOfThePrintedRun(), "OptiDist", "192.168.1.113")).Should().BeTrue();
        (await processing.ProcessPrintMessageAsync(FixtureBytes(PrintFixture), "192.168.1.113"))
            .Should().BeFalse("es el mismo equipo, el mismo identificador y la misma hora de inicio");

        var stored = (await All(samples)).Single();
        stored.Curve.IsEmpty.Should().BeFalse("queda la versión completa, la que llegó por consulta");
        stored.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task A5_PrintedReportFirst_ThenTheResult_CompletesTheSameSample()
    {
        var samples = new InMemorySampleRepository();
        var processing = Pipeline(samples, out var files);

        (await processing.ProcessPrintMessageAsync(FixtureBytes(PrintFixture), "192.168.1.113")).Should().BeTrue();
        var incomplete = (await All(samples)).Single();
        incomplete.Curve.IsEmpty.Should().BeTrue();

        (await processing.ProcessPollResultAsync(PollResultOfThePrintedRun(), "OptiDist", "192.168.1.113"))
            .Should().BeTrue("no se descarta: trae lo que al informe impreso le falta");

        var stored = (await All(samples)).Single();
        stored.Uuid.Should().Be(incomplete.Uuid, "es la misma muestra, completada; no una segunda");
        stored.ReceivedAt.Should().Be(incomplete.ReceivedAt);
        stored.Curve.IsEmpty.Should().BeFalse();
        stored.Fbp.Should().NotBeNull();
        stored.Warnings.Should().BeEmpty("ya no le falta la curva");
        await files.Received(2).WriteSampleArtifactsAsync(Arg.Any<Sample>(), Arg.Any<CancellationToken>());

        // y si el informe impreso llega otra vez, no vuelve a dejarla incompleta
        (await processing.ProcessPrintMessageAsync(FixtureBytes(PrintFixture), "192.168.1.113")).Should().BeFalse();
        (await All(samples)).Single().Curve.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task A5_TwoDifferentRuns_AreNotConfused()
    {
        var samples = new InMemorySampleRepository();
        var processing = Pipeline(samples, out _);
        var otherRun = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(PollResultOfThePrintedRun())
            .Replace("<tTimeAtStart>1776989965</tTimeAtStart>", "<tTimeAtStart>1776999965</tTimeAtStart>")
            .Replace("<tTimeAtEnd>1776992128</tTimeAtEnd>", "<tTimeAtEnd>1777002128</tTimeAtEnd>"));

        (await processing.ProcessPrintMessageAsync(FixtureBytes(PrintFixture), null)).Should().BeTrue();
        (await processing.ProcessPollResultAsync(otherRun, "OptiDist", null)).Should().BeTrue();

        (await All(samples)).Should().HaveCount(2, "mismo identificador pero otra hora de inicio: es otro ensayo");
    }

    // ── A6: valores protegidos en los archivos ──────────────────────────────

    private static Sample WithText(string? op = "LUIS", string id = "LAB-001", string? program = "ASTM D86") => new()
    {
        Uuid = "u1",
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = id,
        Operator = op,
        Program = program,
        StartAt = T0,
        EndAt = T0.AddMinutes(45),
        Ibp = 35.2,
        Fbp = 215.8,
        Residue = 1.2,
        Recovery = 97.5,
        FbpVolume = 96.0,
        EndOfTest = true,
        Curve = DistillationCurve.Create(new[] { new CurvePoint(5.0, 52.1), new CurvePoint(50.0, 130.4) }),
        SourceIp = "192.168.1.10",
        ReceivedAt = T0,
        RawJson = "",
        IsDistillation = true,
    };

    // separa una linea de CSV respetando las comillas (RFC 4180)
    private static List<string> SplitCsv(string line, char delimiter)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == delimiter) { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    [Fact]
    public void A6_MasterRow_KeepsItsColumns_WhenTheOperatorHasAComma()
    {
        var row = SampleFormatters.MasterRow(WithText(op: "Salcedo, Bruno")).TrimEnd('\n');

        var columns = SplitCsv(row, ',');
        columns.Should().HaveCount(13, "antes quedaban 14: la coma del operador corría las demás");
        columns[4].Should().Be("Salcedo, Bruno");
        columns[5].Should().Be("ASTM D86");
    }

    [Fact]
    public void A6_MasterRow_KeepsQuotesAndLineBreaksInsideTheValue()
    {
        var row = SampleFormatters.MasterRow(WithText(id: "tk \"7\"\nbis", program: "a,b")).TrimEnd('\n');

        var columns = SplitCsv(row, ',');
        columns.Should().HaveCount(13);
        columns[3].Should().Be("tk \"7\"\nbis");
        columns[5].Should().Be("a,b");
    }

    [Fact]
    public void A6_MasterRow_WithOrdinaryValues_IsWrittenAsBefore()
    {
        var row = SampleFormatters.MasterRow(WithText());

        row.Should().NotContain("\"");
        row.Should().Contain(",2125,OptiPMD,LAB-001,LUIS,ASTM D86,");
    }

    [Fact]
    public void A6_MasterRow_ATextThatLooksLikeAFormula_IsNotAFormula()
    {
        var columns = SplitCsv(SampleFormatters.MasterRow(WithText(op: "=HYPERLINK(\"x\")", id: "-12.5")).TrimEnd('\n'), ',');

        columns[4].Should().StartWith("'=", "una planilla de cálculo lo tomaría como fórmula");
        columns[3].Should().Be("-12.5", "un número negativo no es una fórmula");
    }

    [Fact]
    public void A6_CurveCsv_ProtectsTheSampleIdentifier()
    {
        var lines = SampleFormatters.CurveCsv(WithText(id: "TK 7, bis")).Split('\n');

        SplitCsv(lines[1], ',').Should().Equal("SampleID", "TK 7, bis");
    }

    [Fact]
    public void A6_ClassicLimsText_AValueCannotAddColumnsOrLines()
    {
        var plain = SampleFormatters.LimsClassicText(WithText(), ";", "\r\n", showKey: true, _showUnit: false);
        var nasty = SampleFormatters.LimsClassicText(WithText(op: "Salcedo; Bruno\r\nturno 2"), ";", "\r\n", showKey: true, _showUnit: false);

        nasty.Split("\r\n").Should().HaveSameCount(plain.Split("\r\n"));
        var operatorLine = nasty.Split("\r\n").Single(l => l.StartsWith("OperatorId;"));
        operatorLine.Should().Be("OperatorId;Salcedo  Bruno turno 2;", "este formato no admite comillas: el separador y el salto pasan a ser espacios");
    }

    [Fact]
    public void A6_LimsEthernetText_AValueCannotSplitALine()
    {
        var plain = SampleFormatters.LimsEthernetTxt(WithText(), alias: null);
        var nasty = SampleFormatters.LimsEthernetTxt(WithText(op: "Salcedo\nBruno", id: "TK\r\n7"), alias: null);

        nasty.Split("\r\n").Should().HaveSameCount(plain.Split("\r\n"));
        nasty.Should().Contain("Sample: TK 7\r\n").And.Contain("User(Instrument): Salcedo Bruno\r\n");
    }

    [Fact]
    public void A6_TheCsvTemplate_ProtectsValuesLikeTheBuiltInFormat()
    {
        var sample = WithText(op: "Salcedo; Bruno", id: "tk \"7\"") with
        {
            Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["Nota"] = "a;b" },
        };
        var template = HotfolderTemplateLoader.LoadAll().Single(t => t.Name == "csv-all");

        var body = HotfolderTemplateRenderer.Render(template, sample, alias: null).Body;

        body.Should().Be(SampleFormatters.SampleAllCsv(sample, alias: null));
        body.Should().Contain("OperatorId;\"Salcedo; Bruno\"\r\n").And.Contain("SampleId;\"tk \"\"7\"\"\"\r\n").And.Contain("Nota;\"a;b\"\r\n");
    }

    [Fact]
    public void A6_TheCurveTemplate_ProtectsValuesLikeTheBuiltInFormat()
    {
        var sample = WithText(id: "TK 7, bis");
        var template = HotfolderTemplateLoader.LoadAll().Single(t => t.Name == "curve-csv");

        HotfolderTemplateRenderer.Render(template, sample, alias: null).Body.Should().Be(SampleFormatters.CurveCsv(sample));
    }

    [Fact]
    public void A6_ATextTemplate_NeverLetsAValueSplitALine()
    {
        var sample = WithText(op: "Salcedo\nBruno");
        var template = HotfolderTemplateLoader.LoadAll().Single(t => t.Name == "lims-ethernet-txt");

        HotfolderTemplateRenderer.Render(template, sample, alias: null).Body
            .Should().Be(SampleFormatters.LimsEthernetTxt(sample, alias: null));
    }

    [Fact]
    public void A6_ATemplate_WithAnUnknownEscaping_IsRejected()
    {
        using var td = new TempDir();
        var path = td.File("mala.json");
        File.WriteAllText(path, """{ "name": "mala", "valueEscaping": "xml", "lines": ["{Serial}"] }""");

        var act = () => HotfolderTemplateLoader.LoadFromFile(path);

        act.Should().Throw<ConfigInvalidException>().WithMessage("*valueEscaping*");
    }

    // ── las muestras que ya estaban guardadas ───────────────────────────────

    private sealed class Stores : IDisposable
    {
        private readonly TempDir _dir = new();
        public SqliteSampleRepository Samples { get; }
        public SqliteRawMessageStore Raw { get; }
        public SqliteInstrumentRepository Instruments { get; }
        public ReinterpretSamplesUseCase Reinterpret { get; }

        public Stores()
        {
            var db = SqliteDatabase.Open(_dir.File("pac.db"));
            Samples = new SqliteSampleRepository(db);
            Raw = new SqliteRawMessageStore(db);
            Instruments = new SqliteInstrumentRepository(db);
            var processing = new SampleProcessingService(
                PluginRegistryImpl.LoadBuiltin(), Samples, Instruments, Raw,
                Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
            Reinterpret = new ReinterpretSamplesUseCase(Raw, Instruments, processing, TimeProvider.System);
        }

        // guarda una muestra y su mensaje original, como si se hubieran recibido antes
        public async Task StoreAsReceivedAsync(Sample sample, RawMessageChannel channel, byte[] raw)
        {
            await Samples.SaveReceivedSampleAsync(sample);
            await Samples.MarkExportedAsync(sample.Uuid);
            var id = await Raw.StoreAsync(channel, raw, sample.ContentHash, sample.SourceIp, sample.ReceivedAt);
            await Raw.MarkAsync(id, RawMessageStatus.Processed, sampleUuid: sample.Uuid);
        }

        public async Task AddInstrumentAsync(string serial, string type, InstrumentConnection connection, string? alias, int samples)
        {
            var instrument = Instrument.NewDiscovered(AnalyzerSerial.Create(serial), type, "172.19.0.1", T0);
            instrument.Connection = connection;
            instrument.SetAlias(alias);
            await Instruments.SaveAsync(instrument);
            for (var i = 0; i < samples; i++) await Instruments.IncrementSampleCountAsync(serial);
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            _dir.Dispose();
        }
    }

    // el informe impreso tal como quedo guardado con el programa anterior
    private static Sample PrintedReportAsItWasStored(byte[] report) => new()
    {
        Uuid = "u-impreso",
        Serial = AnalyzerSerial.Create("215003"),
        AnalyzerType = "OptiDist2",
        SampleIdentifier = "D7",
        Operator = "Salcedo, Bruno",
        Program = "GOL Y TKS",
        StartAt = new DateTimeOffset(2026, 4, 24, 0, 19, 25, TimeSpan.Zero),
        Ibp = 134,
        Residue = 1.6,
        Recovery = 97.7,
        EndOfTest = true,
        Curve = DistillationCurve.Empty(),
        SourceIp = "172.19.0.1",
        ReceivedAt = T0,
        RawJson = Encoding.Latin1.GetString(report),
        ContentHash = Hash(report),
        IsDistillation = true,
    };

    [Fact]
    public async Task Reinterpret_MovesThePrintedSample_ToTheRealInstrument()
    {
        using var s = new Stores();
        var report = FixtureBytes(PrintFixture);
        await s.StoreAsReceivedAsync(PrintedReportAsItWasStored(report), RawMessageChannel.Print, report);
        await s.AddInstrumentAsync("215003", "OptiDist2", InstrumentConnection.Print, alias: null, samples: 1);
        await s.AddInstrumentAsync("15003", "OptiDist", InstrumentConnection.Poll, alias: "OptiDist 15003", samples: 0);

        var result = await s.Reinterpret.ExecuteAsync();

        result.Reviewed.Should().Be(1);
        result.Updated.Should().Be(1);
        result.SerialChanges.Should().Equal("215003 → 15003 (1 muestra)");
        result.RemovedInstruments.Should().Equal("215003");

        var sample = (await s.Samples.FindByUuidAsync("u-impreso"))!;
        sample.Serial.AsString.Should().Be("15003");
        sample.AnalyzerType.Should().Be("OptiDist");
        sample.ReceivedAt.Should().Be(T0, "no cambia cuándo se recibió");
        sample.Warnings.Should().ContainSingle().Which.Should().Contain("sin la curva");
        (await s.Samples.GetExportStateAsync("u-impreso"))!.Value.State.Should().Be(SampleExportState.Exported, "no se vuelve a exportar");
        (await s.Samples.CountAsync(new SampleQueryFilters())).Should().Be(1UL, "no se crea ni se borra ninguna muestra");

        (await s.Instruments.FindBySerialAsync("215003")).Should().BeNull("era solo el número de serie mal leído");
        var real = (await s.Instruments.FindBySerialAsync("15003"))!;
        real.TotalSamples.Should().Be(1UL);
        real.Alias.Should().Be("OptiDist 15003");
        real.Connection.Should().Be(InstrumentConnection.Poll);
    }

    [Fact]
    public async Task Reinterpret_Twice_ChangesNothingTheSecondTime()
    {
        using var s = new Stores();
        var report = FixtureBytes(PrintFixture);
        await s.StoreAsReceivedAsync(PrintedReportAsItWasStored(report), RawMessageChannel.Print, report);

        (await s.Reinterpret.ExecuteAsync()).Updated.Should().Be(1);
        var second = await s.Reinterpret.ExecuteAsync();

        second.Updated.Should().Be(0);
        second.Unchanged.Should().Be(1);
        second.SerialChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task Reinterpret_CreatesTheRealInstrument_IfItWasNotInTheCatalog()
    {
        using var s = new Stores();
        var report = FixtureBytes(PrintFixture);
        await s.StoreAsReceivedAsync(PrintedReportAsItWasStored(report), RawMessageChannel.Print, report);
        await s.AddInstrumentAsync("215003", "OptiDist2", InstrumentConnection.Print, alias: null, samples: 1);

        await s.Reinterpret.ExecuteAsync();

        var created = (await s.Instruments.FindBySerialAsync("15003"))!;
        created.AnalyzerType.Should().Be("OptiDist");
        created.Connection.Should().Be(InstrumentConnection.Print);
        created.TotalSamples.Should().Be(1UL);
    }

    [Fact]
    public async Task Reinterpret_KeepsAnEmptyInstrument_ThatSomeoneEdited()
    {
        using var s = new Stores();
        var report = FixtureBytes(PrintFixture);
        await s.StoreAsReceivedAsync(PrintedReportAsItWasStored(report), RawMessageChannel.Print, report);
        await s.AddInstrumentAsync("215003", "OptiDist2", InstrumentConnection.Print, alias: "Destilación planta", samples: 1);

        var result = await s.Reinterpret.ExecuteAsync();

        result.RemovedInstruments.Should().BeEmpty();
        result.EmptyInstrumentsKept.Should().Equal("215003");
        (await s.Instruments.FindBySerialAsync("215003"))!.TotalSamples.Should().Be(0UL);
    }

    [Fact]
    public async Task Reinterpret_FixesTheTimeAndTheDecimals_OfAResultStoredBefore()
    {
        using var s = new Stores();
        var xml = PollResultOfThePrintedRun();
        var right = OptiDistProtocol.ParseResult(Encoding.UTF8.GetString(xml)).ToSample("192.168.1.113", T0);
        // como quedaba antes: la hora corrida y decimales de mas
        var stored = right with
        {
            Uuid = "u-consulta",
            ContentHash = Hash(xml),
            StartAt = right.StartAt!.Value.AddHours(-3),
            EndAt = right.EndAt!.Value.AddHours(-3),
            Recovery = 97.30000000000001,
        };
        await s.StoreAsReceivedAsync(stored, RawMessageChannel.Poll, xml);

        var result = await s.Reinterpret.ExecuteAsync();

        result.Updated.Should().Be(1);
        result.SerialChanges.Should().BeEmpty();
        var sample = (await s.Samples.FindByUuidAsync("u-consulta"))!;
        sample.StartAt.Should().Be(right.StartAt);
        sample.EndAt.Should().Be(right.EndAt);
        sample.Recovery.Should().Be(97.3);
        sample.Curve.Count.Should().Be(right.Curve.Count);
    }

    [Fact]
    public async Task Reinterpret_TellsWhen_TheCorrectedSample_IsTheSameRunAsAnother()
    {
        using var s = new Stores();
        var report = FixtureBytes(PrintFixture);
        var xml = PollResultOfThePrintedRun();
        await s.StoreAsReceivedAsync(PrintedReportAsItWasStored(report), RawMessageChannel.Print, report);
        var byPoll = OptiDistProtocol.ParseResult(Encoding.UTF8.GetString(xml)).ToSample("192.168.1.113", T0)
            with { Uuid = "u-consulta", ContentHash = Hash(xml) };
        await s.StoreAsReceivedAsync(byPoll, RawMessageChannel.Poll, xml);

        var result = await s.Reinterpret.ExecuteAsync();

        result.RepeatedRuns.Should().Equal("15003 / D7");
        (await s.Samples.CountAsync(new SampleQueryFilters())).Should().Be(2UL, "avisa, pero no borra ninguna");
    }

    [Fact]
    public async Task Reinterpret_LeavesTheSampleAlone_WhenTheMessageCannotBeRead()
    {
        using var s = new Stores();
        var garbage = Encoding.UTF8.GetBytes("esto no es un mensaje de un equipo");
        var sample = WithText() with { Uuid = "u-rara", ContentHash = Hash(garbage) };
        await s.StoreAsReceivedAsync(sample, RawMessageChannel.Lims, garbage);

        var result = await s.Reinterpret.ExecuteAsync();

        result.Skipped.Should().Be(1);
        result.Updated.Should().Be(0);
        result.SkippedReasons.Should().ContainSingle().Which.Should().EndWith("(1)");
        (await s.Samples.FindByUuidAsync("u-rara"))!.Operator.Should().Be("LUIS");
    }
}

// La zona del reloj de los equipos es una sola para todo el programa. Este test
// la cambia, asi que corre solo, sin otros tests al mismo tiempo.
[CollectionDefinition("reloj del equipo", DisableParallelization = true)]
public class InstrumentClockCollection { }

[Collection("reloj del equipo")]
public class OptiDistClockTests
{
    [Fact]
    public void A2_InArgentina_TheRunTimeIsNotTakenAsUtc()
    {
        var previous = InstrumentClock.Zone;
        try
        {
            InstrumentClock.Zone = TimeZoneInfo.CreateCustomTimeZone("ar", TimeSpan.FromHours(-3), "ar", "ar");
            var xml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optidist-result.xml"));

            var result = OptiDistProtocol.ParseResult(xml);

            // el equipo marcaba las 18:02:21; en UTC son las 21:02:21. Antes quedaba 18:02:21 UTC,
            // que en la pantalla se veía como las 15:02:21.
            result.StartAt!.Value.DateTime.Should().Be(new DateTime(2010, 11, 25, 18, 2, 21));
            result.StartAt.Value.UtcDateTime.Should().Be(new DateTime(2010, 11, 25, 21, 2, 21));
        }
        finally { InstrumentClock.Zone = previous; }
    }
}
