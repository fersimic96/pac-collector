using System.Text;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.Services;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Tests.Services;

// el camino completo de un mensaje: guardar el original, interpretar, catalogo,
// repetidos, guardar la muestra, exportar, avisar
public class SampleProcessingServiceTests
{
    private readonly IPluginRegistry _plugins = Substitute.For<IPluginRegistry>();
    private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();
    private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();
    private readonly IRawMessageStore _raw = Substitute.For<IRawMessageStore>();
    private readonly IFileWriter _files = Substitute.For<IFileWriter>();
    private readonly IEventBus _events = Substitute.For<IEventBus>();
    private readonly IMessageInterpreter _plugin = Substitute.For<IMessageInterpreter>();
    private readonly IPrintInterpreter _printPlugin = Substitute.For<IPrintInterpreter>();

    private const long RawId = 77;

    public SampleProcessingServiceTests()
    {
        _raw.StoreAsync(default, default, default!, default, default, default)
            .ReturnsForAnyArgs(RawId);
        _files.WriteUnknownPayloadAsync(default, default, default, default!, default, default)
            .ReturnsForAnyArgs(new UnknownPayloadSaved("/tmp/unknown.bin"));
        _plugins.FindForType("OptiPMD").Returns(_plugin);
    }

    private SampleProcessingService NewSut() =>
        new(_plugins, _samples, _instruments, _raw, _files, _events, TimeProvider.System);

    private static byte[] Json(string analyzerType, string? extra = null)
        => Encoding.UTF8.GetBytes($"{{\"AnalyzerType\":\"{analyzerType}\"{(extra is null ? "" : "," + extra)}}}");

    private static Sample NewSample(string uuid = "u-1", string sampleId = "29", DateTimeOffset? startAt = null) => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = sampleId,
        StartAt = startAt,
        Ibp = 142.7,
        Fbp = 366.9,
        Curve = DistillationCurve.Empty(),
        ReceivedAt = DateTimeOffset.UtcNow,
    };

    // las muestras que se mandaron a guardar, en orden
    private List<Sample> SavedSamples() => _samples.ReceivedCalls()
        .Where(c => c.GetMethodInfo().Name == nameof(ISampleRepository.SaveReceivedSampleAsync))
        .Select(c => (Sample)c.GetArguments()[0]!)
        .ToList();

    private Sample PluginReturns(Sample sample)
    {
        _plugin.ParseMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>()).Returns(sample);
        return sample;
    }

    // ── el mensaje original se guarda siempre, antes que nada ──

    [Fact]
    public async Task RawMessage_IsStoredBeforeAnythingElse()
    {
        PluginReturns(NewSample());

        await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), "10.0.0.5");

        Received.InOrder(() =>
        {
            _raw.StoreAsync(RawMessageChannel.Lims, Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), "10.0.0.5",
                Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
            _plugins.FindForType("OptiPMD");
        });
    }

    [Fact]
    public async Task IfRawMessageCannotBeStored_NothingElseHappens_AndItThrows()
    {
        _raw.StoreAsync(default, default, default!, default, default, default)
            .ThrowsAsyncForAnyArgs(new IOException("disco lleno"));

        var act = () => NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        // se informa con un error propio: es el unico caso en que el mensaje no queda en ningun lado
        (await act.Should().ThrowAsync<MessageNotStoredException>()).WithInnerException<IOException>();
        _plugins.DidNotReceiveWithAnyArgs().FindForType(default!);
        await _samples.DidNotReceiveWithAnyArgs().SaveReceivedSampleAsync(default!, default);
    }

    // ── mensajes que no se pueden atribuir a un plugin ──

    [Fact]
    public async Task NoPluginForType_IsMarkedUnknown_AndReturnsFalse()
    {
        _plugins.FindForType("OptiUnknown").Returns((IMessageInterpreter?)null);

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiUnknown"), null);

        ok.Should().BeFalse();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.Unknown,
            Arg.Is<string?>(r => r!.Contains("OptiUnknown")), null, Arg.Any<CancellationToken>());
        _events.Received(1).Publish(Arg.Is<DomainEvent.UnknownPayloadReceived>(
            e => e.AnalyzerType == "OptiUnknown" && e.SavedPath == "/tmp/unknown.bin"));
    }

    [Theory]
    [InlineData("not json", "invalid JSON")]
    [InlineData("{\"x\":1}", "missing AnalyzerType")]
    [InlineData("[1,2]", "missing AnalyzerType")]
    public async Task UnreadableMessage_IsMarkedUnknown_WithReason(string body, string reason)
    {
        var ok = await NewSut().ProcessRawMessageAsync(Encoding.UTF8.GetBytes(body), null);

        ok.Should().BeFalse();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.Unknown,
            Arg.Is<string?>(r => r!.Contains(reason)), null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownMessage_IfTheFileCopyFails_StillReturnsFalseWithoutThrowing()
    {
        _files.WriteUnknownPayloadAsync(default, default, default, default!, default, default)
            .ThrowsAsyncForAnyArgs(new IOException("carpeta caida"));

        var ok = await NewSut().ProcessRawMessageAsync(Encoding.UTF8.GetBytes("not json"), null);

        ok.Should().BeFalse();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.Unknown, Arg.Any<string?>(), null, Arg.Any<CancellationToken>());
    }

    // ── el plugin no puede interpretar: se rechaza, pero el original queda ──

    [Fact]
    public async Task PluginParseFailure_KeepsTheRawMessage_MarksIt_AndThrows()
    {
        _plugin.ParseMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>())
            .Throws(new MalformedMessageException("falta DataDictionary"));

        var act = () => NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        await act.Should().ThrowAsync<MalformedMessageException>();
        await _raw.Received(1).StoreAsync(RawMessageChannel.Lims, Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Is<string?>(ip => ip == null), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.ParseFailed,
            Arg.Is<string?>(r => r!.Contains("DataDictionary")), null, Arg.Any<CancellationToken>());
        _events.Received(1).Publish(Arg.Any<DomainEvent.PluginParseFailed>());
    }

    // ── camino feliz ──

    [Fact]
    public async Task ValidSample_NewInstrument_RunsFullPipelineInOrder()
    {
        var sample = PluginReturns(NewSample());

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        ok.Should().BeTrue();
        // la muestra que entrega el plugin no se modifica: se guarda una copia con la huella
        sample.ContentHash.Should().BeEmpty();
        SavedSamples().Single().ContentHash.Should().HaveLength(64);
        _events.Received().Publish(Arg.Any<DomainEvent.InstrumentDiscovered>());
        Received.InOrder(() =>
        {
            _samples.SaveReceivedSampleAsync(Arg.Any<Sample>(), Arg.Any<CancellationToken>());
            _raw.MarkAsync(RawId, RawMessageStatus.Processed, null, "u-1", Arg.Any<CancellationToken>());
            _instruments.IncrementSampleCountAsync("2125", Arg.Any<CancellationToken>());
            _files.WriteSampleArtifactsAsync(Arg.Any<Sample>(), Arg.Any<CancellationToken>());
            _samples.MarkExportedAsync("u-1", Arg.Any<CancellationToken>());
        });
        _events.Received().Publish(Arg.Is<DomainEvent.SampleReceived>(e => e.Uuid == "u-1"));
    }

    // ── guardar y confirmar ──

    [Fact]
    public async Task IfTheSampleCannotBeSaved_ItThrows_SoTheInstrumentIsNotConfirmed()
    {
        PluginReturns(NewSample());
        _samples.SaveReceivedSampleAsync(default!, default).ThrowsAsyncForAnyArgs(new IOException("disco lleno"));

        var act = () => NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        await act.Should().ThrowAsync<IOException>();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.SaveFailed, Arg.Any<string?>(), null, Arg.Any<CancellationToken>());
        await _files.DidNotReceiveWithAnyArgs().WriteSampleArtifactsAsync(default!, default);
        _events.DidNotReceive().Publish(Arg.Any<DomainEvent.SampleReceived>());
    }

    [Fact]
    public async Task IfExportFails_TheSampleStaysSaved_IsMarkedFailed_AndItDoesNotThrow()
    {
        PluginReturns(NewSample());
        _files.WriteSampleArtifactsAsync(default!, default).ThrowsAsyncForAnyArgs(new IOException("carpeta de red caida"));

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        ok.Should().BeTrue("la muestra ya esta guardada: al equipo se le confirma");
        await _samples.Received(1).SaveReceivedSampleAsync(Arg.Any<Sample>(), Arg.Any<CancellationToken>());
        await _samples.Received(1).MarkExportFailedAsync("u-1", Arg.Is<string>(r => r.Contains("carpeta de red")), Arg.Any<CancellationToken>());
        await _samples.DidNotReceiveWithAnyArgs().MarkExportedAsync(default!, default);
        _events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e => e.Stage == "write_artifacts"));
    }

    // ── repetidos ──

    [Fact]
    public async Task SameContentAgain_IsDuplicate_AndIsNotSavedTwice()
    {
        PluginReturns(NewSample());
        _samples.ExistsWithContentAsync("2125", Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        ok.Should().BeFalse();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.Duplicate, null, null, Arg.Any<CancellationToken>());
        await _samples.DidNotReceiveWithAnyArgs().SaveReceivedSampleAsync(default!, default);
        _events.Received(1).Publish(Arg.Any<DomainEvent.SampleDuplicateSkipped>());
    }

    [Fact]
    public async Task SameRunWithStartTime_IsDuplicate()
    {
        var start = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
        PluginReturns(NewSample(startAt: start));
        _samples.ExistsForRunAsync("2125", "29", start, Arg.Any<CancellationToken>()).Returns(true);

        (await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null)).Should().BeFalse();
        await _samples.DidNotReceiveWithAnyArgs().SaveReceivedSampleAsync(default!, default);
    }

    [Fact]
    public async Task SameSampleIdWithoutStartTime_ButDifferentContent_IsNotDuplicate()
    {
        // dos ensayos distintos con el mismo identificador y sin hora de inicio:
        // antes el segundo se descartaba
        PluginReturns(NewSample(startAt: null));
        _samples.ExistsWithContentAsync("2125", Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        ok.Should().BeTrue();
        await _samples.DidNotReceiveWithAnyArgs().ExistsForRunAsync(default!, default!, default, default);
        await _samples.Received(1).SaveReceivedSampleAsync(Arg.Any<Sample>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingSampleId_GetsTheSameSyntheticIdForTheSameMessage()
    {
        var message = Json("OptiPMD", "\"n\":1");
        PluginReturns(NewSample(uuid: "a", sampleId: ""));
        await NewSut().ProcessRawMessageAsync(message, null);

        PluginReturns(NewSample(uuid: "b", sampleId: ""));
        await NewSut().ProcessRawMessageAsync(message, null);

        PluginReturns(NewSample(uuid: "c", sampleId: ""));
        await NewSut().ProcessRawMessageAsync(Json("OptiPMD", "\"n\":2"), null);

        var saved = SavedSamples();
        var (first, second, other) = (saved.Single(s => s.Uuid == "a"), saved.Single(s => s.Uuid == "b"), saved.Single(s => s.Uuid == "c"));
        first.SampleIdentifier.Should().StartWith("auto-").And.HaveLength(15);
        second.SampleIdentifier.Should().Be(first.SampleIdentifier);
        other.SampleIdentifier.Should().NotBe(first.SampleIdentifier);
    }

    // ── catalogo ──

    [Fact]
    public async Task DisabledInstrument_MessageIsKeptButNoSampleIsSaved()
    {
        PluginReturns(NewSample());
        var disabled = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", null, DateTimeOffset.UtcNow);
        disabled.Enabled = false;
        _instruments.FindBySerialAsync("2125", Arg.Any<CancellationToken>()).Returns(disabled);

        var ok = await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), null);

        ok.Should().BeFalse();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.InstrumentDisabled, Arg.Any<string?>(), null, Arg.Any<CancellationToken>());
        await _samples.DidNotReceiveWithAnyArgs().SaveReceivedSampleAsync(default!, default);
    }

    [Fact]
    public async Task KnownInstrument_IsTouched_NotRediscovered()
    {
        PluginReturns(NewSample());
        var known = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "10.0.0.1", DateTimeOffset.UnixEpoch);
        _instruments.FindBySerialAsync("2125", Arg.Any<CancellationToken>()).Returns(known);

        await NewSut().ProcessRawMessageAsync(Json("OptiPMD"), "10.0.0.9");

        known.LastIp.Should().Be("10.0.0.9");
        known.LastSeenAt.Should().BeAfter(DateTimeOffset.UnixEpoch);
        _events.DidNotReceive().Publish(Arg.Any<DomainEvent.InstrumentDiscovered>());
    }

    // ── impresion: mismo camino ──

    [Fact]
    public async Task Print_NoPluginMatches_IsMarkedUnknown()
    {
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(Array.Empty<IPrintInterpreter>());

        var ok = await NewSut().ProcessPrintMessageAsync(new byte[] { 1, 2, 3 }, null);

        ok.Should().BeFalse();
        await _raw.Received(1).StoreAsync(RawMessageChannel.Print, Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
            Arg.Is<string?>(ip => ip == null), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.Unknown, Arg.Any<string?>(), null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Print_ValidReport_IsSavedAndNewInstrumentIsRegisteredAsPrint()
    {
        var sample = NewSample(uuid: "p-1");
        _printPlugin.ParsePrintMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>()).Returns(sample);
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(new[] { _printPlugin });

        var ok = await NewSut().ProcessPrintMessageAsync(new byte[] { 1, 2, 3 }, null);

        ok.Should().BeTrue();
        await _samples.Received(1).SaveReceivedSampleAsync(Arg.Is<Sample>(s => s.Uuid == sample.Uuid), Arg.Any<CancellationToken>());
        await _instruments.Received(1).UpsertOnContactAsync(
            Arg.Is<Instrument>(i => i.Connection == InstrumentConnection.Print), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Print_IfTheFirstInterpreterCannotReadIt_TheNextOneIsTried()
    {
        var first = Substitute.For<IPrintInterpreter>();
        first.ParsePrintMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>())
            .Throws(new MalformedMessageException("no es mio"));
        var sample = NewSample(uuid: "p-2");
        _printPlugin.ParsePrintMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>()).Returns(sample);
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(new[] { first, _printPlugin });

        var ok = await NewSut().ProcessPrintMessageAsync(new byte[] { 1, 2, 3 }, null);

        ok.Should().BeTrue();
        await _samples.Received(1).SaveReceivedSampleAsync(Arg.Is<Sample>(s => s.Uuid == sample.Uuid), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Print_IfNoInterpreterCanReadIt_ItIsMarkedAndRejected()
    {
        _printPlugin.ParsePrintMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>())
            .Throws(new MalformedMessageException("encabezado roto"));
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(new[] { _printPlugin });

        var act = () => NewSut().ProcessPrintMessageAsync(new byte[] { 1, 2, 3 }, null);

        await act.Should().ThrowAsync<MalformedMessageException>();
        await _raw.Received(1).MarkAsync(RawId, RawMessageStatus.ParseFailed,
            Arg.Is<string?>(r => r!.Contains("encabezado roto")), null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MessageThatIsNotValidUtf8_IsStillRead()
    {
        // el OptiFuel manda el simbolo de grado en la codificacion de Windows (0xB0), que no es UTF-8 valido
        PluginReturns(NewSample());
        var bytes = new List<byte>(Encoding.ASCII.GetBytes("{\"AnalyzerType\":\"OptiPMD\",\"Unit\":\""));
        bytes.Add(0xB0);
        bytes.AddRange(Encoding.ASCII.GetBytes("C\"}"));

        var ok = await NewSut().ProcessRawMessageAsync(bytes.ToArray(), null);

        ok.Should().BeTrue();
    }
}
