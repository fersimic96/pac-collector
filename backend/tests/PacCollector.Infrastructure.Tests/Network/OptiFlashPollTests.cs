using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Network.Poll;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests.Network;

// El OptiFlash por consulta. No tiene codigo propio: se lee con una ficha en JSON
// (Network/Poll/Specs/optiflash.json). Los dos mensajes de estos tests son los que
// entrego un OptiFlash real el 20/11/2026.
public class OptiFlashPollTests
{
    private static string Fixture(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static byte[] FixtureBytes(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static IPollProtocol OptiFlash()
        => PollProtocols.Builtin.Single(p => p.AnalyzerType == "OptiFlash");

    // ── el protocolo ────────────────────────────────────────────────────────

    [Fact]
    public void ItIsOneOfTheProtocolsTheProgramBrings_AndOnlyAsks()
    {
        var protocol = OptiFlash();

        protocol.RootTag.Should().Be("OptiFlash");
        protocol.StatusRequest.Should().Be(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiFlash version=\"1\"><Request><command>Get</command><argument>PollStatus</argument></Request></OptiFlash>");
        protocol.ResultRequest.Should().EndWith("<argument>Result</argument></Request></OptiFlash>");
        var check = () => PollProtocols.EnsureKnownRequests(protocol);
        check.Should().NotThrow("al equipo solo se le manda Get PollStatus, Get Result y la confirmacion");
    }

    [Fact]
    public void ItsConfirmation_IsTheMessageIrisSends()
    {
        // el OptiFlash ofrece el mismo resultado hasta que se le confirma. El mensaje
        // es el del plugin de IRIS (Pac.OptiFlash 3.1.0): Set ResultAck, sin mas datos.
        OptiFlash().AckRequest.Should().Be(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiFlash version=\"1\"><Request><command>Set</command><argument>ResultAck</argument></Request></OptiFlash>");
    }

    [Fact]
    public void TheRealStatus_GivesTheSignatureOfItsNotice()
    {
        // el numero de novedades, la muestra y la hora de fin: mientras no cambien, el
        // resultado que ofrece es el que ya se le pidio
        OptiFlash().ReadStatus(Fixture("optiflash-status.xml")).ResultMarker.Should().Be("483|go10 14hs|1795186019");
    }

    [Fact]
    public void TheRealStatus_GivesSerial_State_AndTheNewResultFlag()
    {
        var status = OptiFlash().ReadStatus(Fixture("optiflash-status.xml"));

        status.SerialNumber.Should().Be("100164");
        status.StatusText.Should().Be("Ready");
        status.HasNewResult.Should().BeTrue("en el mensaje real ulNewData vale 483, que tiene el primer bit encendido");
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("1", true)]
    [InlineData("482", false)]   // todos los bits de 483 menos el primero
    public void TheNewResultFlag_IsTheBitTheSpecSays(string newData, bool expected)
    {
        var xml = Fixture("optiflash-status.xml").Replace("<ulNewData>483</ulNewData>", $"<ulNewData>{newData}</ulNewData>");

        OptiFlash().ReadStatus(xml).HasNewResult.Should().Be(expected);
    }

    // ── el resultado real ───────────────────────────────────────────────────

    [Fact]
    public void TheRealResult_BecomesASample()
    {
        var received = new DateTimeOffset(2026, 11, 20, 20, 16, 0, TimeSpan.Zero);
        var interpreter = OptiFlash().CreateInterpreter();

        var sample = interpreter.ParseMessage(FixtureBytes("optiflash-result.xml"), "192.168.1.111", received);

        sample.Serial.AsString.Should().Be("100164");
        sample.AnalyzerType.Should().Be("OptiFlash");
        sample.SampleIdentifier.Should().Be("yt24 c");
        sample.Operator.Should().Be("Paula");
        sample.Program.Should().Be("ASTM D93A");
        sample.Extra["FlashPoint"].Should().Be("57.0", "el equipo manda 57000 milésimas");
        sample.Extra["CorrectedFlashPoint"].Should().Be("60.0");
        sample.Extra["ExpectedFlashPoint"].Should().Be("50.0");
        sample.Extra["MaxSampleTemperature"].Should().Be("57.3");
        sample.Extra["AtmPressure"].Should().Be("89.4kPa");
        sample.Extra["Standard"].Should().Be("ASTM D93A");
        sample.Extra.Should().NotContainKey("FirePoint", "en ese ensayo no se midió el punto de fuego: el equipo manda 0");
        sample.Extra.Should().NotContainKey("Alarms", "un dato vacío no se guarda");
        sample.Units["FlashPoint"].Should().Be("°C");
        sample.Warnings.Should().BeEmpty();
        sample.Curve.IsEmpty.Should().BeTrue();
        sample.IsDistillation.Should().BeFalse();
        sample.RawFormat.Should().Be("xml");
        sample.SourceIp.Should().Be("192.168.1.111");
        sample.Validate().Should().BeEmpty();
    }

    [Fact]
    public void TheTimeOfTheRun_IsTheInstrumentWallClock_LikeTheOptiDist()
    {
        var sample = OptiFlash().CreateInterpreter().ParseMessage(FixtureBytes("optiflash-result.xml"), null, DateTimeOffset.UtcNow);

        // el equipo manda 1795177840 segundos desde 1970, contados en su reloj (hora local)
        var wallClock = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddSeconds(1795177840);
        sample.StartAt.Should().Be(InstrumentClock.ToInstant(wallClock));
        (sample.EndAt - sample.StartAt).Should().Be(TimeSpan.FromSeconds(1795178444 - 1795177840));
    }

    [Fact]
    public void ItShowsBothFlashPoints_AndTheCorrectedOneAsTheMainResult()
    {
        var interpreter = OptiFlash().CreateInterpreter();

        interpreter.Presentation.Visualization.Should().Be("scalar");
        interpreter.Presentation.PrimaryKeys.Should().Equal("CorrectedFlashPoint", "FlashPoint");
        interpreter.Presentation.PrimaryUnit.Should().Be("°C");
        interpreter.FieldDescriptions["FlashPoint"].Label.Should().Be("Punto de inflamación medido");
        interpreter.FieldDescriptions["CorrectedFlashPoint"].Label.Should().Be("Punto de inflamación corregido");
    }

    [Fact]
    public void AValueWithoutData_IsNotStored_AndOneThatIsNotANumber_LeavesAWarning()
    {
        var xml = Fixture("optiflash-result.xml")
            .Replace("<lExpectedFP>50000</lExpectedFP>", "<lExpectedFP>-2147483648</lExpectedFP>")
            .Replace("<lMaxSampleTmp>57300</lMaxSampleTmp>", "<lMaxSampleTmp>alto</lMaxSampleTmp>");

        var sample = OptiFlash().CreateInterpreter().ParseMessage(Encoding.UTF8.GetBytes(xml), null, DateTimeOffset.UtcNow);

        sample.Extra.Should().NotContainKey("ExpectedFlashPoint");
        sample.Extra.Should().NotContainKey("MaxSampleTemperature");
        sample.Warnings.Should().ContainSingle().Which.Should().Contain("MaxSampleTemperature").And.Contain("alto");
        sample.Extra["FlashPoint"].Should().Be("57.0", "lo demás se lee igual");
    }

    [Fact]
    public void AMeasuredFirePoint_IsStored()
    {
        var xml = Fixture("optiflash-result.xml").Replace("<lFirePoint>0</lFirePoint>", "<lFirePoint>71500</lFirePoint>");

        var sample = OptiFlash().CreateInterpreter().ParseMessage(Encoding.UTF8.GetBytes(xml), null, DateTimeOffset.UtcNow);

        sample.Extra["FirePoint"].Should().Be("71.5");
    }

    [Fact]
    public void AnAnswerFromAnotherKindOfInstrument_IsRejected()
    {
        // en la direccion donde el 20/11 estaba el OptiFlash, el 27/11 contesto un OptiDist
        var act = () => OptiFlash().ReadStatus(Fixture("optidist-status.xml"));

        act.Should().Throw<MalformedMessageException>().WithMessage("*OptiFlash*");
    }

    [Fact]
    public void AResultWithoutSerial_IsRejected()
    {
        var xml = Fixture("optiflash-result.xml").Replace("<m_achInstrumentSN>100164</m_achInstrumentSN>", "<m_achInstrumentSN></m_achInstrumentSN>");

        var act = () => OptiFlash().CreateInterpreter().ParseMessage(Encoding.UTF8.GetBytes(xml), null, DateTimeOffset.UtcNow);

        act.Should().Throw<MalformedMessageException>();
    }

    // ── en el programa ──────────────────────────────────────────────────────

    [Fact]
    public void ItAppearsAsAPlugin_AndAsAnInstrumentType()
    {
        var registry = PluginRegistryImpl.LoadBuiltin();

        var plugin = registry.List().Single(p => p.Id == "optiflash-poll-builtin");
        plugin.Kind.Should().Be("poll");
        plugin.SupportedTypes.Should().Equal("OptiFlash");
        var type = registry.DescribeTypes().Single(t => t.AnalyzerType == "OptiFlash");
        type.Presentation.PrimaryKeys.Should().Contain("CorrectedFlashPoint");
        type.Fields.Should().ContainKey("FlashPoint");
    }

    [Fact]
    public async Task AResultReadFromTheInstrument_GoesThroughTheSamePathAsAnyOtherSample()
    {
        var samples = new InMemorySampleRepository();
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        var files = Substitute.For<IFileWriter>();
        var processing = new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), samples, Substitute.For<IInstrumentRepository>(),
            raw, files, Substitute.For<IEventBus>(), TimeProvider.System);

        (await processing.ProcessPollResultAsync(FixtureBytes("optiflash-result.xml"), "OptiFlash", "192.168.1.111")).Should().BeTrue();
        // el equipo vuelve a ofrecer el mismo resultado: no entra dos veces
        (await processing.ProcessPollResultAsync(FixtureBytes("optiflash-result.xml"), "OptiFlash", "192.168.1.111")).Should().BeFalse();

        var saved = (await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Should().ContainSingle().Subject;
        saved.AnalyzerType.Should().Be("OptiFlash");
        saved.Extra["CorrectedFlashPoint"].Should().Be("60.0");
        await files.Received(1).WriteSampleArtifactsAsync(Arg.Any<PacCollector.Domain.Entities.Sample>(), Arg.Any<CancellationToken>());
    }

    // ── lo que una ficha no puede hacer ─────────────────────────────────────

    private const string GoodSpec = """
        {
          "pluginId": "optix-poll", "displayName": "Equipo X", "analyzerType": "OptiX",
          "primaryKeys": ["Valor"],
          "poll": {
            "rootTag": "OptiX",
            "status": { "serialField": "sn" },
            "result": { "serialField": "sn", "sampleIdField": "muestra", "values": [ { "key": "Valor", "field": "lValor", "divideBy": 100 } ] }
          }
        }
        """;

    [Fact]
    public void AnotherInstrumentWithTheSameProtocol_IsJustAnotherSpec()
    {
        var protocol = new ConfigurablePollProtocol(PollSpecLoader.Parse(GoodSpec, "prueba"));
        PollProtocols.EnsureKnownRequests(protocol);
        protocol.AckRequest.Should().BeNull("una ficha que no dice resultAck no confirma nada");

        var status = protocol.ReadStatus("<OptiX version=\"1\"><PollStatus><sn>77</sn><ulNewData>1</ulNewData></PollStatus></OptiX>");
        var sample = protocol.CreateInterpreter().ParseMessage(
            Encoding.UTF8.GetBytes("<OptiX version=\"1\"><Result><sn>77</sn><muestra>M-1</muestra><lValor>1234</lValor></Result></OptiX>"),
            null, DateTimeOffset.UtcNow);

        status.SerialNumber.Should().Be("77");
        status.HasNewResult.Should().BeTrue();
        sample.SampleIdentifier.Should().Be("M-1");
        sample.Extra["Valor"].Should().Be("12.34");
    }

    [Theory]
    [InlineData("\"rootTag\": \"OptiX\"", "\"rootTag\": \"OptiX version=\\\"1\\\"><Request><command>Set</command\"", "rootTag")]
    [InlineData("\"status\": { \"serialField\": \"sn\" }", "\"status\": { }", "serialField")]
    [InlineData("\"primaryKeys\": [\"Valor\"]", "\"primaryKeys\": [\"Otro\"]", "primaryKeys")]
    [InlineData("\"divideBy\": 100", "\"divideBy\": 0", "divideBy")]
    [InlineData("\"field\": \"lValor\"", "\"field\": \"../lValor\"", "Valor")]
    [InlineData("\"status\": { \"serialField\": \"sn\" }", "\"status\": { \"serialField\": \"sn\", \"resultMarkerFields\": [\"a b\"] }", "resultMarkerFields")]
    public void ABadSpec_IsRejected_SayingWhy(string good, string bad, string expectedInTheError)
    {
        GoodSpec.Should().Contain(good);

        var act = () => PollSpecLoader.Parse(GoodSpec.Replace(good, bad), "prueba");

        act.Should().Throw<ConfigInvalidException>().WithMessage($"*{expectedInTheError}*");
    }
}
