using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Persistence.Sqlite;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests;

// C4 de la prueba con equipos reales del 27/11/2026: el equipo vuelve a mandar un
// ensayo que ya estaba guardado, con algun dato distinto. Se hace lo mismo que IRIS:
// se actualiza lo guardado y no se vuelve a exportar. Ademas queda un aviso.
public class ResentSampleTests
{
    private static string FixtureText(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    // el resultado real de un OptiDist, tal como lo entrega cuando se le pregunta
    private static byte[] Result(string @operator = "PAC", string extra = "")
        => Encoding.UTF8.GetBytes(FixtureText("optidist-result.xml")
            .Replace("<chOperator>PAC</chOperator>", $"<chOperator>{@operator}</chOperator>{extra}"));

    // un mensaje por red de un OptiPMD
    private static byte[] Pmd(string fbp) => Encoding.UTF8.GetBytes(
        "{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"3145\",\"SampleIdentifier\":\"NF-205\","
        + "\"OperatorId\":\"MARTIN\",\"ProgramName\":\"ASTM D7345\",\"StartRunDate\":\"29 Nov 2026\",\"StartRunTime\":\"16:10\","
        + "\"IBP\":\"35.2\",\"FBP\":\"" + fbp + "\",\"Recovered_0010\":\"52.0\",\"Recovered_0050\":\"98.5\",\"Recovered_0090\":\"165.0\"}}");

    private sealed class Lab : IDisposable
    {
        private readonly TempDir _dir = new();
        public SqliteSampleRepository Samples { get; }
        public SqliteRawMessageStore Raw { get; }
        public IEventBus Events { get; } = Substitute.For<IEventBus>();
        public SampleProcessingService Processing { get; }
        public List<Sample> Written { get; } = new();

        public Lab()
        {
            var db = SqliteDatabase.Open(_dir.File("pac.db"));
            Samples = new SqliteSampleRepository(db);
            Raw = new SqliteRawMessageStore(db);
            var files = Substitute.For<IFileWriter>();
            files.WriteSampleArtifactsAsync(Arg.Do<Sample>(Written.Add), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            Processing = new SampleProcessingService(
                PluginRegistryImpl.LoadBuiltin(), Samples, new SqliteInstrumentRepository(db), Raw,
                files, Events, TimeProvider.System);
        }

        public Task<bool> Poll(byte[] result) => Processing.ProcessPollResultAsync(result, "OptiDist", "192.168.1.113");

        public async Task<Sample> OnlySampleAsync()
            => (await Samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Should().ContainSingle().Subject;

        public int Updates() => Events.ReceivedCalls().Count(c => c.GetArguments()[0] is DomainEvent.SampleUpdated);

        public void Dispose() => _dir.Dispose();
    }

    private static IEnumerable<string> Notes(Sample s)
        => s.Warnings.Where(w => w.StartsWith(SampleComparison.ResentNotePrefix, StringComparison.Ordinal));

    [Fact]
    public async Task TheSameRunWithChangedData_UpdatesWhatWasStored_AndIsNotExportedAgain()
    {
        using var lab = new Lab();
        (await lab.Poll(Result())).Should().BeTrue();
        var first = await lab.OnlySampleAsync();
        first.Operator.Should().Be("PAC");

        // el operador corrigio su nombre en el equipo y el equipo volvio a entregar el ensayo
        var accepted = await lab.Poll(Result(@operator: "GIANI"));

        accepted.Should().BeTrue("se le confirma al equipo");
        var stored = await lab.OnlySampleAsync();
        stored.Uuid.Should().Be(first.Uuid, "es la misma muestra, no una nueva");
        stored.ReceivedAt.Should().Be(first.ReceivedAt);
        stored.Operator.Should().Be("GIANI", "queda el dato que mandó el equipo la última vez");
        stored.Curve.Points.Should().Equal(first.Curve.Points);
        Notes(stored).Should().ContainSingle().Which.Should().Contain("No se volvió a exportar");
        lab.Written.Should().ContainSingle("igual que IRIS: no se vuelve a exportar")
            .Which.Operator.Should().Be("PAC", "lo exportado es lo que había llegado primero");
        (await lab.Samples.GetExportStateAsync(first.Uuid))!.Value.State.Should().Be(SampleExportState.Exported);
        lab.Updates().Should().Be(1, "queda avisado en el registro y en la pantalla");
    }

    [Fact]
    public async Task TheSameMessageAgain_IsStillJustARepeat()
    {
        using var lab = new Lab();
        await lab.Poll(Result());
        await lab.Poll(Result(@operator: "GIANI"));

        (await lab.Poll(Result(@operator: "GIANI"))).Should().BeFalse("es idéntico a lo que ya está guardado");

        Notes(await lab.OnlySampleAsync()).Should().ContainSingle();
        lab.Updates().Should().Be(1);
    }

    [Fact]
    public async Task SeveralResends_LeaveOnlyOneNote()
    {
        using var lab = new Lab();
        await lab.Poll(Result());
        await lab.Poll(Result(@operator: "GIANI"));

        (await lab.Poll(Result())).Should().BeTrue("volvió a cambiar respecto de lo guardado");

        var stored = await lab.OnlySampleAsync();
        stored.Operator.Should().Be("PAC");
        Notes(stored).Should().ContainSingle();
        lab.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task DifferentBytesButTheSameData_ChangeNothing()
    {
        using var lab = new Lab();
        await lab.Poll(Result());

        // el mismo resultado, con un comentario de mas en el XML: no es el mismo mensaje
        // byte por byte, pero los datos son los mismos
        (await lab.Poll(Result(extra: "<!-- reenviado -->"))).Should().BeFalse();

        Notes(await lab.OnlySampleAsync()).Should().BeEmpty();
        lab.Updates().Should().Be(0);
    }

    [Fact]
    public async Task AMessageSentByNetwork_IsUpdatedTheSameWay()
    {
        using var lab = new Lab();
        (await lab.Processing.ProcessRawMessageAsync(Pmd(fbp: "201.4"), "192.168.1.102")).Should().BeTrue();

        (await lab.Processing.ProcessRawMessageAsync(Pmd(fbp: "203.0"), "192.168.1.102")).Should().BeTrue();

        var stored = await lab.OnlySampleAsync();
        stored.Fbp.Should().Be(203.0);
        stored.Channel.Should().Be("lims");
        Notes(stored).Should().ContainSingle();
        lab.Written.Should().ContainSingle();
    }

    [Fact]
    public async Task ThePrintedReportOfARunAlreadyReadByPolling_IsNotAChange()
    {
        // el mismo ensayo llega por otro camino, con menos datos: no pisa lo guardado
        using var lab = new Lab();
        var polled = Encoding.UTF8.GetBytes(FixtureText("optidist-result.xml")
            .Replace("<chSerialNumber>00001</chSerialNumber>", "<chSerialNumber>15003</chSerialNumber>")
            .Replace("<chSampleNo>TemplateResult</chSampleNo>", "<chSampleNo>D7</chSampleNo>")
            .Replace("<tTimeAtStart>1290708141</tTimeAtStart>", "<tTimeAtStart>1776989965</tTimeAtStart>")
            .Replace("<tTimeAtEnd>1290710304</tTimeAtEnd>", "<tTimeAtEnd>1776992128</tTimeAtEnd>"));
        await lab.Poll(polled);
        var before = await lab.OnlySampleAsync();
        var printed = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optidist2_print_215003.bin"));

        (await lab.Processing.ProcessPrintMessageAsync(printed, "192.168.1.113")).Should().BeFalse();

        var after = await lab.OnlySampleAsync();
        after.Curve.Points.Should().Equal(before.Curve.Points, "la curva que trajo la consulta no se pierde");
        Notes(after).Should().BeEmpty();
        lab.Updates().Should().Be(0);
    }

    [Fact]
    public async Task ReinterpretingAnUpdatedSample_KeepsTheNote()
    {
        using var lab = new Lab();
        await lab.Poll(Result());
        await lab.Poll(Result(@operator: "GIANI"));
        var messages = await lab.Raw.ListByStatusAsync(RawMessageStatus.Processed, 0, 10);

        var outcomes = new List<ReinterpretOutcome>();
        foreach (var message in messages) outcomes.Add((await lab.Processing.ReinterpretAsync(message)).Outcome);

        outcomes.Should().NotContain(ReinterpretOutcome.Updated, "volver a interpretar no deshace la actualización");
        var stored = await lab.OnlySampleAsync();
        stored.Operator.Should().Be("GIANI");
        Notes(stored).Should().ContainSingle();
    }

    // ── cuando se considera "el mismo camino" ───────────────────────────────

    private static Sample Stored(string channel, string rawFormat) => new()
    {
        Serial = AnalyzerSerial.Create("15003"),
        AnalyzerType = "OptiDist",
        Curve = DistillationCurve.Empty(),
        Channel = channel,
        RawFormat = rawFormat,
    };

    [Theory]
    [InlineData("poll", "xml", "poll", true)]
    [InlineData("lims", "json", "lims", true)]
    [InlineData("print", "json", "print", true)]
    [InlineData("poll", "xml", "print", false)]    // el informe impreso de un ensayo leido por consulta
    [InlineData("lims", "json", "print", false)]
    // muestras guardadas antes de que se anotara el camino
    [InlineData("", "xml", "poll", true)]          // lo guardado en XML llego por consulta
    [InlineData("", "json", "lims", false)]        // no se sabe si llego por red o por impresion: no se toca
    [InlineData("", "json", "print", false)]
    public void TheUpdate_OnlyAppliesToTheSamePath(string storedChannel, string storedFormat, string incomingChannel, bool expected)
    {
        var incoming = Stored(incomingChannel, incomingChannel == "poll" ? "xml" : "json");

        SampleComparison.SamePath(Stored(storedChannel, storedFormat), incoming).Should().Be(expected);
    }
}
