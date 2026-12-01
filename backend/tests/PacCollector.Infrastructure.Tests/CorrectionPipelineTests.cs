using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Filesystem;
using PacCollector.Infrastructure.Hotfolder;
using PacCollector.Infrastructure.Persistence.Sqlite;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests;

// La correccion de valores, de punta a punta: el mensaje real del OptiFuel entra por
// el camino de la muestra, con la base y los plugins de verdad.
//
// LOS FACTORES SON INVENTADOS. Los reales salen del script del laboratorio.
public class CorrectionPipelineTests
{
    // el ensayo real del 20/11: SampleID "IS4 20.11", RON 89.0, MON 83.4
    private const string RealResult = "optifuel-result.json";
    // lo que manda el boton "Test transfer" del equipo: SampleID "TestSampleID", todo en cero
    private const string TestTransfer = "optifuel-test-transfer.json";

    private static byte[] Message(string fixture, string? sampleId = null)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture)));
        if (sampleId is not null)
        {
            text.Should().Contain("\"SampleID\":\"IS4 20.11\"");
            text = text.Replace("\"SampleID\":\"IS4 20.11\"", $"\"SampleID\":\"{sampleId}\"");
        }
        return Encoding.Latin1.GetBytes(text);
    }

    private static CorrectionRuleSet Rules(bool enabled = true) => new()
    {
        AnalyzerType = "OptiFuel",
        Enabled = enabled,
        Points =
        [
            new SamplePointDefinition("PB11", ["PB11"]),
            new SamplePointDefinition("TK112", ["TK112", "112"]),
        ],
        Rules =
        [
            new CorrectionRule("RON", ["PB11"], 1.01m, 0m, 1),
            new CorrectionRule("RON", ["TK112"], 0.99m, 0m, 1),
            new CorrectionRule("MON", ["PB11", "TK112"], 1.02m, -0.5m, 1),
        ],
        IgnoreSampleIds = ["TestSampleID"],
    };

    // todo lo que hace falta para recibir un mensaje, con una base de verdad
    private sealed class Lab : IDisposable
    {
        private readonly TempDir _dir = new();
        public SqliteSampleRepository Samples { get; }
        public SqliteRawMessageStore Raw { get; }
        public SqliteCorrectionRuleStore RuleStore { get; }
        public IFileWriter Files { get; } = Substitute.For<IFileWriter>();
        public IEventBus Events { get; } = Substitute.For<IEventBus>();
        public SampleProcessingService Processing { get; }
        public List<Sample> Written { get; } = new();

        public Lab()
        {
            var db = SqliteDatabase.Open(_dir.File("pac.db"));
            Samples = new SqliteSampleRepository(db);
            Raw = new SqliteRawMessageStore(db);
            RuleStore = new SqliteCorrectionRuleStore(db);
            Files.WriteSampleArtifactsAsync(Arg.Do<Sample>(Written.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            Processing = new SampleProcessingService(
                PluginRegistryImpl.LoadBuiltin(), Samples, new SqliteInstrumentRepository(db), Raw,
                Files, Events, TimeProvider.System, corrections: RuleStore);
        }

        public async Task<Sample> OnlySampleAsync()
            => (await Samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Should().ContainSingle().Subject;

        public void Dispose() => _dir.Dispose();
    }

    // ── sin reglas, nada cambia ─────────────────────────────────────────────

    [Fact]
    public async Task WithoutRules_TheSampleGoesOutAsBefore()
    {
        using var lab = new Lab();

        (await lab.Processing.ProcessRawMessageAsync(Message(RealResult), "192.168.1.30")).Should().BeTrue();

        var stored = await lab.OnlySampleAsync();
        stored.Correction.Should().BeNull();
        lab.Written.Should().ContainSingle().Which.Extra["RON"].Should().Be("89.0");
        (await lab.Samples.GetExportStateAsync(stored.Uuid))!.Value.State.Should().Be(SampleExportState.Exported);
    }

    [Fact]
    public async Task WithRulesSwitchedOff_TheSampleGoesOutAsBefore()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules(enabled: false));

        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);

        (await lab.OnlySampleAsync()).Correction.Should().BeNull();
        lab.Written.Should().ContainSingle().Which.Extra["RON"].Should().Be("89.0");
    }

    [Fact]
    public async Task RulesOfOneInstrumentType_DoNotTouchAnother()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules() with { AnalyzerType = "OptiPMD" });

        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);

        (await lab.OnlySampleAsync()).Correction.Should().BeNull();
    }

    // ── corregida ───────────────────────────────────────────────────────────

    [Fact]
    public async Task ARecognisedPoint_TheCorrectedValuesGoOut_TheOriginalOnesStayStored()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());

        (await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "tk 112 alc"), null)).Should().BeTrue();

        var stored = await lab.OnlySampleAsync();
        stored.Extra["RON"].Should().Be("89.0", "en la base queda lo que mandó el equipo");
        stored.Extra["MON"].Should().Be("83.4");
        stored.Correction!.Status.Should().Be(CorrectionStatus.Corrected);
        stored.Correction.SamplePoint.Should().Be("TK112");
        stored.Correction.RuleSetVersion.Should().Be(1);
        stored.Correction.Applied.Should().HaveCount(2);

        var written = lab.Written.Should().ContainSingle().Subject;
        written.Extra["RON"].Should().Be("88.1", "89,0 × 0,99");
        written.Extra["MON"].Should().Be("84.6", "83,4 × 1,02 − 0,5");
        written.Extra["Density"].Should().Be("654.9", "lo que no lleva regla sale como llegó");
        (await lab.Samples.GetExportStateAsync(stored.Uuid))!.Value.State.Should().Be(SampleExportState.Exported);
    }

    [Fact]
    public async Task TheSameRunTwice_IsStillARepeat()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "TK112"), null);

        (await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "TK112"), null)).Should().BeFalse();

        lab.Written.Should().ContainSingle("la repetida no se exporta de nuevo");
    }

    // ── retenida ────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnUnrecognisedPoint_TheSampleIsStoredAndAcknowledged_ButNothingGoesOut()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());

        // el ensayo real: "IS4 20.11" no es ninguno de los puntos
        var accepted = await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);

        accepted.Should().BeTrue("se le confirma al equipo: si se le rechazara, la reenviaría sin fin");
        var stored = await lab.OnlySampleAsync();
        stored.Correction!.Status.Should().Be(CorrectionStatus.Held);
        stored.Correction.SamplePointText.Should().Be("IS4 20.11");
        stored.IsHeldFromExport.Should().BeTrue();
        lab.Written.Should().BeEmpty("mandarla sin corregir es justo lo que hay que evitar");
        (await lab.Samples.GetExportStateAsync(stored.Uuid))!.Value.State.Should().Be(SampleExportState.Held);
        lab.Events.Received(1).Publish(Arg.Is<DomainEvent>(e =>
            e is DomainEvent.SampleHeld && ((DomainEvent.SampleHeld)e).Reason.Contains("IS4 20.11")));
    }

    [Fact]
    public async Task AHeldSample_IsNotTakenByTheExportRetry()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);

        var result = await new RetryExportsUseCase(lab.Samples, lab.Processing).ExecuteAsync();

        result.Tried.Should().Be(0);
        lab.Written.Should().BeEmpty();
        // y aunque alguien la mande a exportar a mano, no sale
        (await lab.Processing.ExportAsync(await lab.OnlySampleAsync())).Should().BeFalse();
        lab.Written.Should().BeEmpty();
    }

    [Fact]
    public async Task HeldSamples_CanBeListed()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);              // retenida
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "PB-11"), null);     // corregida

        var held = await lab.Samples.ListPaginatedAsync(new SampleQueryFilters(CorrectionStatus: "held"), 0, 10);
        var corrected = await lab.Samples.ListPaginatedAsync(new SampleQueryFilters(CorrectionStatus: "corrected"), 0, 10);

        held.Should().ContainSingle().Which.SampleIdentifier.Should().Be("IS4 20.11");
        corrected.Should().ContainSingle().Which.SampleIdentifier.Should().Be("PB-11");
        (await lab.Samples.CountAsync(new SampleQueryFilters(CorrectionStatus: "held"))).Should().Be(1UL);
    }

    // ── liberar una retenida ────────────────────────────────────────────────

    [Fact]
    public async Task AssigningThePoint_CorrectsFromTheOriginalValues_AndExports()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);
        var held = await lab.OnlySampleAsync();
        var review = new ReviewHeldSampleUseCase(lab.Samples, lab.RuleStore, lab.Processing);

        var result = await review.ExecuteAsync(held.Uuid, "pb11");

        result.Ok.Should().BeTrue();
        result.Sample!.Correction!.Status.Should().Be("corrected");
        result.Sample.Correction.AssignedByHand.Should().BeTrue();
        var stored = await lab.OnlySampleAsync();
        stored.Uuid.Should().Be(held.Uuid, "es la misma muestra");
        stored.Extra["RON"].Should().Be("89.0");
        stored.Correction!.SamplePoint.Should().Be("PB11");
        lab.Written.Should().ContainSingle().Which.Extra["RON"].Should().Be("89.9", "89,0 × 1,01");
        (await lab.Samples.GetExportStateAsync(held.Uuid))!.Value.State.Should().Be(SampleExportState.Exported);
    }

    [Fact]
    public async Task ReviewingAgainAfterFixingTheRules_ReleasesTheSample()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);
        var held = await lab.OnlySampleAsync();
        // el laboratorio agrega "IS4" como otra forma de escribir PB11
        await lab.RuleStore.SaveAsync(Rules() with
        {
            Points = [new SamplePointDefinition("PB11", ["PB11", "IS4"]), new SamplePointDefinition("TK112", ["TK112", "112"])],
        });

        var result = await new ReviewHeldSampleUseCase(lab.Samples, lab.RuleStore, lab.Processing).ExecuteAsync(held.Uuid, null);

        result.Ok.Should().BeTrue();
        result.Sample!.Correction!.Status.Should().Be("corrected");
        result.Sample.Correction.AssignedByHand.Should().BeFalse();
        result.Sample.Correction.RuleSetVersion.Should().Be(2);
        lab.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task AReviewThatCannotBeDone_ChangesNothing()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult), null);                 // retenida
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "TK112"), null);        // corregida
        var all = await lab.Samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10);
        var held = all.Single(s => s.IsHeldFromExport);
        var corrected = all.Single(s => !s.IsHeldFromExport);
        var review = new ReviewHeldSampleUseCase(lab.Samples, lab.RuleStore, lab.Processing);
        lab.Written.Clear();

        (await review.ExecuteAsync("no-existe", "PB11")).Found.Should().BeFalse();
        (await review.ExecuteAsync(held.Uuid, "PB99")).Errors.Should().ContainSingle().Which.Should().Contain("PB99");
        (await review.ExecuteAsync(corrected.Uuid, "PB11")).Errors.Should().ContainSingle().Which.Should().Contain("no está retenida");

        // con las reglas apagadas tampoco: liberarla la mandaria sin corregir
        await lab.RuleStore.SaveAsync(Rules(enabled: false));
        (await review.ExecuteAsync(held.Uuid, "PB11")).Errors.Should().ContainSingle().Which.Should().Contain("activas");

        lab.Written.Should().BeEmpty();
        (await lab.Samples.FindByUuidAsync(held.Uuid))!.Correction!.Status.Should().Be(CorrectionStatus.Held);
        (await lab.Samples.FindByUuidAsync(corrected.Uuid))!.Correction!.SamplePoint.Should().Be("TK112");
    }

    // ── el mensaje de prueba del equipo ─────────────────────────────────────

    [Fact]
    public async Task TheTestTransferMessage_IsStored_ButNeitherCorrectedNorExported()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());

        (await lab.Processing.ProcessRawMessageAsync(Message(TestTransfer), null)).Should().BeTrue();

        var stored = await lab.OnlySampleAsync();
        stored.SampleIdentifier.Should().Be("TestSampleID");
        stored.Correction!.Status.Should().Be(CorrectionStatus.Excluded);
        lab.Written.Should().BeEmpty();
        lab.Events.DidNotReceive().Publish(Arg.Any<DomainEvent.SampleHeld>());
    }

    // ── nunca sale el valor original ────────────────────────────────────────

    [Fact]
    public async Task NoOutputFormat_CarriesTheInstrumentValueOfACorrectedSample()
    {
        using var lab = new Lab();
        // tres decimales, para que el valor original y el corregido no se confundan con ningun otro numero del mensaje
        await lab.RuleStore.SaveAsync(Rules() with { Rules = [new CorrectionRule("RON", ["TK112"], 0.99m, 0m, 3)] });
        var raw = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Message(RealResult, "TK112")).Replace("\"89.0\"", "\"77.777\""));
        await lab.Processing.ProcessRawMessageAsync(raw, null);
        var written = lab.Written.Should().ContainSingle().Subject;
        const string original = "77.777", corrected = "76.999";   // 77,777 × 0,99 = 76,99923

        var outputs = new Dictionary<string, string>
        {
            ["txt clásico de LIMS"] = SampleFormatters.LimsClassicText(written, ";", "\r\n", showKey: true, _showUnit: true),
            ["csv de la muestra"] = SampleFormatters.SampleAllCsv(written, "alias"),
            ["txt LIMS Ethernet"] = SampleFormatters.LimsEthernetTxt(written, "alias"),
            ["fila del csv maestro"] = SampleFormatters.MasterRow(written),
            ["csv de la curva"] = SampleFormatters.CurveCsv(written),
        };
        var templates = HotfolderTemplateLoader.LoadAll();
        templates.Should().NotBeEmpty();
        foreach (var template in templates)
            outputs[$"plantilla {template.Name}"] = HotfolderTemplateRenderer.Render(template, written, "alias").Body;

        foreach (var (name, body) in outputs)
            body.Should().NotContain(original, $"el valor del equipo no puede salir en: {name}");
        outputs.Values.Should().Contain(body => body.Contains(corrected), "el corregido sí sale");

        // el informe legible es el unico que nombra el valor del equipo, y lo hace rotulado
        var report = SampleFormatters.LegibleReport(written);
        report.Should().Contain($"RON: valor del equipo {original} × 0.99 = {corrected}");
        report.Split(original).Length.Should().Be(2, "figura una sola vez, en la sección de corrección");
        report.Should().Contain("Punto de muestreo: TK112");
    }

    // ── volver a interpretar no rehace la correccion ────────────────────────

    [Fact]
    public async Task Reinterpreting_KeepsTheCorrectionTheSampleHad_EvenIfTheFactorChangedLater()
    {
        using var lab = new Lab();
        await lab.RuleStore.SaveAsync(Rules());
        await lab.Processing.ProcessRawMessageAsync(Message(RealResult, "TK112"), null);
        await lab.RuleStore.SaveAsync(Rules() with { Rules = [new CorrectionRule("RON", ["TK112"], 0.5m, 0m, 1)] });
        var message = (await lab.Raw.ListByStatusAsync(RawMessageStatus.Processed, 0, 10)).Single();

        var result = await lab.Processing.ReinterpretAsync(message);

        result.Outcome.Should().Be(ReinterpretOutcome.Unchanged);
        var stored = await lab.OnlySampleAsync();
        stored.Correction!.RuleSetVersion.Should().Be(1, "lo ya informado no cambia porque cambie un factor");
        stored.Correction.Applied.Single(a => a.Analyte == "RON").CorrectedText.Should().Be("88.1");
    }

    // ── las reglas, guardadas con historial ─────────────────────────────────

    [Fact]
    public async Task EverySave_IsANewVersion_AndOldOnesAreKept()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        var store = new SqliteCorrectionRuleStore(SqliteDatabase.Open(path));
        store.Current("OptiFuel").Should().BeNull();
        store.ListCurrent().Should().BeEmpty();

        var first = await store.SaveAsync(Rules());
        var second = await store.SaveAsync(Rules() with { Rules = [new CorrectionRule("RON", ["PB11"], 1.015m, 0.2m, 2)] });

        first.Version.Should().Be(1);
        second.Version.Should().Be(2);
        store.Current("optifuel")!.Version.Should().Be(2, "el tipo de equipo no distingue mayúsculas");
        var history = await store.HistoryAsync("OptiFuel");
        history.Select(h => h.Version).Should().Equal(2, 1);
        history[1].Rules.Should().HaveCount(3, "la versión anterior queda como estaba");

        // al volver a abrir la base, las vigentes siguen ahi, con los numeros exactos
        var reopened = new SqliteCorrectionRuleStore(SqliteDatabase.Open(path));
        var rule = reopened.Current("OptiFuel")!.Rules.Should().ContainSingle().Subject;
        rule.Slope.Should().Be(1.015m);
        rule.Intercept.Should().Be(0.2m);
        rule.Decimals.Should().Be(2);
        reopened.Current("OptiFuel")!.IgnoreSampleIds.Should().Equal("TestSampleID");
        reopened.ListCurrent().Should().ContainSingle();
    }

    [Fact]
    public async Task AGroupOfPoints_StillWorksAfterReopeningTheDatabase()
    {
        using var td = new TempDir();
        var path = td.File("pac.db");
        await new SqliteCorrectionRuleStore(SqliteDatabase.Open(path)).SaveAsync(Rules() with
        {
            Groups = new Dictionary<string, IReadOnlyList<string>> { ["Tanques"] = ["TK112"] },
            Rules = [new CorrectionRule("RON", ["@TANQUES"], 0.99m, 0m, 1)],
        });

        var rules = new SqliteCorrectionRuleStore(SqliteDatabase.Open(path)).Current("OptiFuel")!;

        rules.Validate().Should().BeEmpty();
        rules.RuleFor("RON", "TK112").Should().NotBeNull("el nombre del grupo no distingue mayúsculas");
    }
}
