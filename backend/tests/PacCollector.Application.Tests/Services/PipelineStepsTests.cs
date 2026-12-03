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

// Los pasos del camino de la muestra, cada uno por separado. Antes estaban todos
// dentro de SampleProcessingService y solo se podian probar recorriendo el camino
// entero. El camino completo se sigue probando en SampleProcessingServiceTests.
public class PipelineStepsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static Sample NewSample(string sampleId = "29", DateTimeOffset? startAt = null, bool withCurve = false, bool distillation = false) => new()
    {
        Uuid = Guid.NewGuid().ToString(),
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = sampleId,
        StartAt = startAt,
        IsDistillation = distillation,
        Curve = withCurve ? DistillationCurve.Create(new[] { new CurvePoint(10, 190), new CurvePoint(50, 260) }) : DistillationCurve.Empty(),
        ReceivedAt = Now,
    };

    // ── pasos 2 y 3: interpretar ────────────────────────────────────────────

    public class Interpreting
    {
        private readonly IPluginRegistry _plugins = Substitute.For<IPluginRegistry>();
        private readonly IMessageInterpreter _plugin = Substitute.For<IMessageInterpreter>();

        private MessageInterpretation Sut() => new(_plugins);

        [Theory]
        [InlineData("esto no es json", "invalid JSON")]
        [InlineData("{\"Otro\":1}", "missing AnalyzerType field")]
        [InlineData("[1,2]", "missing AnalyzerType field")]
        public void AMessageThatDoesNotSayItsType_IsUnknown(string message, string reason)
        {
            var result = Sut().Interpret(RawMessageChannel.Lims, Bytes(message), null, "10.0.0.1", Now);

            result.IsUnknown.Should().BeTrue();
            result.UnknownReason.Should().Be(reason);
            result.AnalyzerType.Should().BeNull();
            result.Sample.Should().BeNull();
        }

        [Fact]
        public void ATypeWithoutPlugin_IsUnknown_ButTheTypeIsKept()
        {
            _plugins.FindForType("OptiXYZ").Returns((IMessageInterpreter?)null);

            var result = Sut().Interpret(RawMessageChannel.Lims, Bytes("{\"AnalyzerType\":\"OptiXYZ\"}"), null, null, Now);

            result.IsUnknown.Should().BeTrue();
            result.AnalyzerType.Should().Be("OptiXYZ");
            result.UnknownReason.Should().Contain("OptiXYZ");
        }

        [Fact]
        public void WhenThePluginCanReadIt_TheSampleComesOut()
        {
            var sample = NewSample();
            _plugins.FindForType("OptiPMD").Returns(_plugin);
            _plugin.ParseMessage(default, default, default).ReturnsForAnyArgs(sample);

            var result = Sut().Interpret(RawMessageChannel.Lims, Bytes("{\"AnalyzerType\":\" OptiPMD \"}"), null, "10.0.0.1", Now);

            result.Sample.Should().BeSameAs(sample);
            result.AnalyzerType.Should().Be("OptiPMD", "se le quitan los espacios");
            result.IsUnknown.Should().BeFalse();
            result.Failure.Should().BeNull();
        }

        [Fact]
        public void WhenThePluginCannotReadIt_TheErrorComesBack_NotThrown()
        {
            _plugins.FindForType("OptiPMD").Returns(_plugin);
            _plugin.ParseMessage(default, default, default).ThrowsForAnyArgs(new MalformedMessageException("falta la serie"));

            var result = Sut().Interpret(RawMessageChannel.Lims, Bytes("{\"AnalyzerType\":\"OptiPMD\"}"), null, null, Now);

            result.Failure.Should().BeOfType<MalformedMessageException>().Which.Message.Should().Contain("falta la serie");
            result.FailureLabel.Should().Be("OptiPMD");
            result.Sample.Should().BeNull();
            result.IsUnknown.Should().BeFalse("no es lo mismo no tener plugin que tenerlo y que falle");
        }

        [Fact]
        public void AResultAskedToAnInstrument_UsesTheTypeFromTheCatalog_NotFromTheMessage()
        {
            var sample = NewSample();
            _plugins.FindForType("OptiDist").Returns(_plugin);
            _plugin.ParseMessage(default, default, default).ReturnsForAnyArgs(sample);

            var result = Sut().Interpret(RawMessageChannel.Poll, Bytes("<OptiDist/>"), "OptiDist", null, Now);

            result.Sample.Should().BeSameAs(sample);
            result.AnalyzerType.Should().Be("OptiDist");
        }

        [Fact]
        public void APrintedReport_NobodyRecognizes_IsUnknown()
        {
            _plugins.FindPrintCandidates(default).ReturnsForAnyArgs(Array.Empty<IPrintInterpreter>());

            var result = Sut().Interpret(RawMessageChannel.Print, Bytes("informe"), null, null, Now);

            result.UnknownReason.Should().Be("no print plugin matched");
        }

        [Fact]
        public void APrintedReport_IsReadByTheFirstPluginThatCan()
        {
            var first = Substitute.For<IPrintInterpreter>();
            var second = Substitute.For<IPrintInterpreter>();
            var sample = NewSample();
            first.ParsePrintMessage(default, default, default).ThrowsForAnyArgs(new MalformedMessageException("no es mío"));
            second.ParsePrintMessage(default, default, default).ReturnsForAnyArgs(sample);
            _plugins.FindPrintCandidates(default).ReturnsForAnyArgs(new[] { first, second });

            var result = Sut().Interpret(RawMessageChannel.Print, Bytes("informe"), null, null, Now);

            result.Sample.Should().BeSameAs(sample);
            result.AnalyzerType.Should().BeNull("un informe impreso no declara su tipo: se toma el de la muestra");
        }

        [Fact]
        public void APrintedReport_NoPluginCouldRead_ComesBackWithTheLastError()
        {
            var first = Substitute.For<IPrintInterpreter>();
            var second = Substitute.For<IPrintInterpreter>();
            first.ParsePrintMessage(default, default, default).ThrowsForAnyArgs(new MalformedMessageException("primero"));
            second.ParsePrintMessage(default, default, default).ThrowsForAnyArgs(new MalformedMessageException("segundo"));
            _plugins.FindPrintCandidates(default).ReturnsForAnyArgs(new[] { first, second });

            var result = Sut().Interpret(RawMessageChannel.Print, Bytes("informe"), null, null, Now);

            result.Failure!.Message.Should().Contain("segundo");
            result.FailureLabel.Should().Be("print");
        }
    }

    // ── terminar de armar la muestra ────────────────────────────────────────

    [Fact]
    public void Finishing_PutsTheHash_AndAnIdentifierIfThereIsNone()
    {
        var withId = SampleFinisher.Finish(NewSample("29"), "abc");
        var withoutId = SampleFinisher.Finish(NewSample(""), "abc");
        var again = SampleFinisher.Finish(NewSample(""), "abc");

        withId.ContentHash.Should().Be("abc");
        withId.SampleIdentifier.Should().Be("29");
        withoutId.SampleIdentifier.Should().StartWith("auto-").And.HaveLength(15);
        again.SampleIdentifier.Should().Be(withoutId.SampleIdentifier, "el mismo mensaje da siempre el mismo identificador");
    }

    [Fact]
    public void Finishing_AddsWhatIsMissing_OnlyOnce()
    {
        var once = SampleFinisher.Finish(NewSample(distillation: true), "abc");
        var twice = SampleFinisher.Finish(once, "abc");

        once.Warnings.Should().ContainSingle().Which.Should().Contain("sin la curva");
        twice.Warnings.Should().ContainSingle("terminarla dos veces no repite el aviso");
    }

    [Fact]
    public void TheHash_IsTheSameForTheSameBytes()
    {
        SampleFinisher.HashOf(Bytes("hola")).Should().Be(SampleFinisher.HashOf(Bytes("hola")));
        SampleFinisher.HashOf(Bytes("hola")).Should().NotBe(SampleFinisher.HashOf(Bytes("hola ")));
        SampleFinisher.HashOf(Bytes("hola")).Should().HaveLength(64);
    }

    // ── paso 4: el catalogo ─────────────────────────────────────────────────

    public class Catalog
    {
        private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();
        private readonly IEventBus _events = Substitute.For<IEventBus>();

        [Theory]
        [InlineData(RawMessageChannel.Lims, InstrumentConnection.LimsEthernet)]
        [InlineData(RawMessageChannel.Print, InstrumentConnection.Print)]
        [InlineData(RawMessageChannel.Poll, InstrumentConnection.Poll)]
        public async Task ANewInstrument_IsAdded_WithTheWayItArrived(RawMessageChannel channel, InstrumentConnection expected)
        {
            var step = new InstrumentCatalogStep(_instruments, _events, null);

            var enabled = await step.RegisterContactAsync(NewSample(), "OptiPMD", channel, "192.168.1.20", Now, default);

            enabled.Should().BeTrue();
            await _instruments.Received(1).UpsertOnContactAsync(
                Arg.Is<Instrument>(i => i.Serial.AsString == "2125" && i.Connection == expected && i.LastIp == "192.168.1.20"),
                Arg.Any<CancellationToken>());
            _events.Received(1).Publish(Arg.Is<DomainEvent.InstrumentDiscovered>(e => e.Serial == "2125" && e.Ip == "192.168.1.20"));
        }

        [Fact]
        public async Task AKnownInstrument_IsOnlyTouched_AndSaysIfItIsEnabled()
        {
            var existing = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "192.168.1.20", Now.AddDays(-1));
            existing.Enabled = false;
            _instruments.FindBySerialAsync("2125", Arg.Any<CancellationToken>()).Returns(existing);
            var step = new InstrumentCatalogStep(_instruments, _events, null);

            var enabled = await step.RegisterContactAsync(NewSample(), "OptiPMD", RawMessageChannel.Lims, "192.168.1.21", Now, default);

            enabled.Should().BeFalse();
            existing.LastSeenAt.Should().Be(Now);
            existing.LastIp.Should().Be("192.168.1.21");
            _events.DidNotReceive().Publish(Arg.Any<DomainEvent.InstrumentDiscovered>());
        }
    }

    // ── paso 5: repetidas ───────────────────────────────────────────────────

    public class Duplicates
    {
        private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();

        [Fact]
        public async Task TheSameMessage_IsARepeat()
        {
            _samples.ExistsWithContentAsync("2125", "abc", Arg.Any<CancellationToken>()).Returns(true);

            var found = await new DuplicateCheck(_samples).FindAsync(NewSample() with { ContentHash = "abc" }, default);

            found.Duplicate.Should().BeTrue();
            found.Incomplete.Should().BeNull();
        }

        [Fact]
        public async Task WithoutStartTime_OnlyTheSameMessageCounts()
        {
            var found = await new DuplicateCheck(_samples).FindAsync(NewSample(startAt: null), default);

            found.Duplicate.Should().BeFalse();
            await _samples.DidNotReceiveWithAnyArgs().ExistsForRunAsync(default!, default!, default, default);
        }

        [Fact]
        public async Task TheSameRun_IsARepeat()
        {
            var start = Now.AddHours(-1);
            _samples.ExistsForRunAsync("2125", "29", start, Arg.Any<CancellationToken>()).Returns(true);
            _samples.FindForRunAsync("2125", "29", start, null, Arg.Any<CancellationToken>())
                .Returns(NewSample(startAt: start, withCurve: true, distillation: true));

            var found = await new DuplicateCheck(_samples).FindAsync(NewSample(startAt: start, withCurve: true, distillation: true), default);

            found.Duplicate.Should().BeTrue();
        }

        [Fact]
        public async Task TheSameRun_StoredWithoutCurve_ComesBackToBeCompleted()
        {
            var start = Now.AddHours(-1);
            var incomplete = NewSample(startAt: start, withCurve: false, distillation: true);
            _samples.ExistsForRunAsync("2125", "29", start, Arg.Any<CancellationToken>()).Returns(true);
            _samples.FindForRunAsync("2125", "29", start, null, Arg.Any<CancellationToken>()).Returns(incomplete);

            var found = await new DuplicateCheck(_samples).FindAsync(NewSample(startAt: start, withCurve: true, distillation: true), default);

            found.Duplicate.Should().BeFalse("no se descarta: trae lo que a la guardada le falta");
            found.Incomplete.Should().BeSameAs(incomplete);
        }
    }

    // ── paso 1 y la bitacora del mensaje ────────────────────────────────────

    public class Journal
    {
        private readonly IRawMessageStore _raw = Substitute.For<IRawMessageStore>();
        private readonly IFileWriter _files = Substitute.For<IFileWriter>();
        private readonly IEventBus _events = Substitute.For<IEventBus>();

        private RawMessageJournal Sut() => new(_raw, _files, _events);

        [Fact]
        public async Task IfTheMessageCannotBeStored_ItSaysSoWithItsOwnError()
        {
            _raw.StoreAsync(default, default, default!, default, default, default).ThrowsAsyncForAnyArgs(new IOException("disco lleno"));

            var act = () => Sut().StoreAsync(RawMessageChannel.Lims, Bytes("x"), "abc", null, Now, default);

            (await act.Should().ThrowAsync<MessageNotStoredException>()).WithMessage("*disco lleno*");
        }

        [Fact]
        public async Task AnUnknownMessage_IsMarked_CopiedToAFile_AndAnnounced()
        {
            _files.WriteUnknownPayloadAsync(default, default, default, default!, default, default)
                .ReturnsForAnyArgs(new UnknownPayloadSaved("/data/_unknown/x.bin"));

            await Sut().UnknownAsync(77, Bytes("abc"), "OptiXYZ", "10.0.0.1", "no plugin", Now, default);

            await _raw.Received(1).MarkAsync(77, RawMessageStatus.Unknown, "no plugin", null, Arg.Any<CancellationToken>());
            _events.Received(1).Publish(Arg.Is<DomainEvent.UnknownPayloadReceived>(
                e => e.AnalyzerType == "OptiXYZ" && e.Bytes == 3UL && e.SavedPath == "/data/_unknown/x.bin"));
        }

        [Fact]
        public async Task IfTheCopyFails_TheMessageIsStillMarkedAndAnnounced()
        {
            _files.WriteUnknownPayloadAsync(default, default, default, default!, default, default)
                .ThrowsAsyncForAnyArgs(new IOException("carpeta de solo lectura"));

            await Sut().UnknownAsync(77, Bytes("abc"), null, null, "invalid JSON", Now, default);

            await _raw.Received(1).MarkAsync(77, RawMessageStatus.Unknown, "invalid JSON", null, Arg.Any<CancellationToken>());
            _events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e => e.Stage == "write_unknown_payload"));
            _events.Received(1).Publish(Arg.Is<DomainEvent.UnknownPayloadReceived>(e => e.SavedPath == ""));
        }

        [Fact]
        public async Task IfNotEvenTheFailureCanBeWritten_TheOriginalErrorIsNotHidden()
        {
            _raw.MarkAsync(default, default, default, default, default).ThrowsAsyncForAnyArgs(new IOException("base bloqueada"));

            var act = () => Sut().SaveFailedAsync(77, "save_sample", NewSample(), "disco lleno");

            await act.Should().NotThrowAsync();
            _events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e => e.Stage == "save_sample" && e.Reason == "disco lleno"));
        }
    }

    // ── paso 7: exportar ────────────────────────────────────────────────────

    public class Exporting
    {
        private readonly IFileWriter _files = Substitute.For<IFileWriter>();
        private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();
        private readonly IEventBus _events = Substitute.For<IEventBus>();

        [Fact]
        public async Task WhenTheFilesAreWritten_TheSampleIsMarkedExported()
        {
            var sample = NewSample();

            (await new SampleExporter(_files, _samples, _events).ExportAsync(sample)).Should().BeTrue();

            await _samples.Received(1).MarkExportedAsync(sample.Uuid, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task WhenWritingFails_ItDoesNotThrow_AndTheExportStaysPending()
        {
            var sample = NewSample();
            _files.WriteSampleArtifactsAsync(default!, default).ThrowsAsyncForAnyArgs(new IOException("carpeta de red caída"));

            (await new SampleExporter(_files, _samples, _events).ExportAsync(sample)).Should().BeFalse();

            await _samples.Received(1).MarkExportFailedAsync(sample.Uuid, "carpeta de red caída", Arg.Any<CancellationToken>());
            await _samples.DidNotReceiveWithAnyArgs().MarkExportedAsync(default!, default);
            _events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e => e.Stage == "write_artifacts"));
        }

        // ── la carpeta destino del equipo: va aparte, con su propio estado ───────

        [Theory]
        [InlineData(FolderWriteResult.Written, SampleFolderState.Written)]
        [InlineData(FolderWriteResult.NoFolder, SampleFolderState.Waiting)]
        [InlineData(FolderWriteResult.NotApplicable, SampleFolderState.None)]
        public async Task TheFolderFile_LeavesItsResultOnTheSample(FolderWriteResult written, SampleFolderState expected)
        {
            var sample = NewSample();
            _files.WriteToFolderAsync(sample, Arg.Any<CancellationToken>()).Returns(written);

            (await new SampleExporter(_files, _samples, _events).ExportAsync(sample)).Should().BeTrue();

            await _files.Received(1).WriteSampleArtifactsAsync(sample, Arg.Any<CancellationToken>());
            await _samples.Received(1).MarkFolderStateAsync(sample.Uuid, expected, null, Arg.Any<CancellationToken>());
            await _samples.Received(1).MarkExportedAsync(sample.Uuid, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task WhenTheFolderFails_ItDoesNotThrow_TheOwnFilesStayExported_AndTheSampleIsMarkedFailed()
        {
            var sample = NewSample();
            _files.WriteToFolderAsync(default!, default).ThrowsAsyncForAnyArgs(new IOException("carpeta de red caída"));

            (await new SampleExporter(_files, _samples, _events).ExportAsync(sample)).Should().BeTrue(
                "los archivos propios del programa quedaron escritos");

            await _samples.Received(1).MarkExportedAsync(sample.Uuid, Arg.Any<CancellationToken>());
            await _samples.Received(1).MarkFolderStateAsync(sample.Uuid, SampleFolderState.Failed, "carpeta de red caída", Arg.Any<CancellationToken>());
            _events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e =>
                e.Stage == "write_folder" && e.Serial == "2125" && e.Reason == "carpeta de red caída"));
        }

        [Fact]
        public async Task WhenTheOwnFilesFail_TheFolderFileIsWrittenAnyway()
        {
            var sample = NewSample();
            _files.WriteSampleArtifactsAsync(default!, default).ThrowsAsyncForAnyArgs(new IOException("disco lleno"));
            _files.WriteToFolderAsync(sample, Arg.Any<CancellationToken>()).Returns(FolderWriteResult.Written);

            (await new SampleExporter(_files, _samples, _events).ExportAsync(sample)).Should().BeFalse();

            await _samples.Received(1).MarkExportFailedAsync(sample.Uuid, "disco lleno", Arg.Any<CancellationToken>());
            await _samples.Received(1).MarkFolderStateAsync(sample.Uuid, SampleFolderState.Written, null, Arg.Any<CancellationToken>());
        }

        [Fact]
        public async Task DeliveringToTheFolder_DoesNotWriteTheOwnFilesAgain()
        {
            var sample = NewSample();
            _files.WriteToFolderAsync(sample, Arg.Any<CancellationToken>()).Returns(FolderWriteResult.Written);

            var delivery = await new SampleExporter(_files, _samples, _events).DeliverToFolderAsync(sample);

            delivery.Should().Be(new FolderDelivery(SampleFolderState.Written));
            await _files.DidNotReceiveWithAnyArgs().WriteSampleArtifactsAsync(default!, default);
            await _samples.DidNotReceiveWithAnyArgs().MarkExportedAsync(default!, default);
        }

        [Fact]
        public async Task RetryingTheOwnFiles_DoesNotSendTheFolderFileAgain()
        {
            var sample = NewSample();

            (await new SampleExporter(_files, _samples, _events).WriteOwnFilesAsync(sample)).Should().BeTrue();

            await _files.DidNotReceiveWithAnyArgs().WriteToFolderAsync(default!, default);
            await _samples.DidNotReceiveWithAnyArgs().MarkFolderStateAsync(default!, default, default, default);
        }
    }
}
