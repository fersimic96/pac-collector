using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Tests.UseCases;

public class RetryExportsUseCaseTests
{
    private static Sample S(string uuid) => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create("2125"),
        AnalyzerType = "OptiPMD",
        SampleIdentifier = uuid,
        Curve = DistillationCurve.Empty(),
        ReceivedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task RetriesEveryPendingSample_AndReportsWhatHappened()
    {
        var samples = Substitute.For<ISampleRepository>();
        var files = Substitute.For<IFileWriter>();
        var good = S("ok");
        var bad = S("mal");
        samples.ListNotExportedAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>()).Returns(new[] { good, bad });
        files.WriteSampleArtifactsAsync(bad, Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("carpeta caida"));
        var processing = new SampleProcessingService(
            Substitute.For<IPluginRegistry>(), samples, Substitute.For<IInstrumentRepository>(),
            Substitute.For<IRawMessageStore>(), files, Substitute.For<IEventBus>(), TimeProvider.System);

        var result = await new RetryExportsUseCase(samples, processing).ExecuteAsync();

        result.Should().Be(new RetryExportsResult(Tried: 2, Exported: 1, StillFailing: 1));
        await samples.Received(1).MarkExportedAsync("ok", Arg.Any<CancellationToken>());
        await samples.Received(1).MarkExportFailedAsync("mal", Arg.Any<string>(), Arg.Any<CancellationToken>());
        // el archivo de la carpeta destino tiene su propio reintento: aca no se manda de nuevo
        await files.DidNotReceiveWithAnyArgs().WriteToFolderAsync(default!, default);
    }

    [Fact]
    public async Task AfterRetrying_AsksToBringDownTheSamplesStillWaitingForTheirFolder()
    {
        var samples = Substitute.For<ISampleRepository>();
        samples.ListNotExportedAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<Sample>());
        samples.CountAwaitingFolderAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, int> { ["15003"] = 4 });
        var processing = new SampleProcessingService(
            Substitute.For<IPluginRegistry>(), samples, Substitute.For<IInstrumentRepository>(),
            Substitute.For<IRawMessageStore>(), Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        var asked = new List<string>();
        var queue = new FolderDeliveryQueue(samples, (serial, _) =>
        {
            lock (asked) asked.Add(serial);
            return Task.CompletedTask;
        });

        var result = await new RetryExportsUseCase(samples, processing, queue).ExecuteAsync();
        await queue.WhenIdleAsync();

        result.Should().Be(new RetryExportsResult(Tried: 0, Exported: 0, StillFailing: 0));
        asked.Should().Equal("15003");
    }
}

// que se le contesta a un equipo que manda un informe a imprimir
public class ReceivePrintUseCaseTests
{
    private readonly IPluginRegistry _plugins = Substitute.For<IPluginRegistry>();
    private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();
    private readonly IRawMessageStore _raw = Substitute.For<IRawMessageStore>();

    private ReceivePrintUseCase Sut() => new(new SampleProcessingService(
        _plugins, _samples, Substitute.For<IInstrumentRepository>(), _raw,
        Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System));

    private void PluginThatReturns(Func<Sample> parse)
    {
        var plugin = Substitute.For<IPrintInterpreter>();
        plugin.ParsePrintMessage(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string?>(), Arg.Any<DateTimeOffset>()).Returns(_ => parse());
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(new[] { plugin });
    }

    private static Sample NewSample() => new()
    {
        Uuid = "p",
        Serial = AnalyzerSerial.Create("8076"),
        AnalyzerType = "OptiFZP",
        SampleIdentifier = "m",
        Curve = DistillationCurve.Empty(),
        ReceivedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task NewSample_IsSampleSaved()
    {
        PluginThatReturns(NewSample);

        (await Sut().ExecuteAsync(new byte[] { 1 }, null)).Should().Be(PrintReceiveOutcome.SampleSaved);
    }

    [Fact]
    public async Task ReportNobodyRecognises_IsKept()
    {
        _plugins.FindPrintCandidates(Arg.Any<ReadOnlyMemory<byte>>()).Returns(Array.Empty<IPrintInterpreter>());

        (await Sut().ExecuteAsync(new byte[] { 1 }, null)).Should().Be(PrintReceiveOutcome.Kept);
    }

    [Fact]
    public async Task ReportThatCannotBeInterpreted_IsKept_BecauseTheOriginalIsStored()
    {
        PluginThatReturns(() => throw new PacCollector.Domain.Errors.MalformedMessageException("encabezado roto"));

        (await Sut().ExecuteAsync(new byte[] { 1 }, null)).Should().Be(PrintReceiveOutcome.Kept);
        await _raw.ReceivedWithAnyArgs(1).StoreAsync(default, default, default!, default, default, default);
    }

    [Fact]
    public async Task ReportThatCannotBeStored_IsNotStored()
    {
        _raw.StoreAsync(default, default, default!, default, default, default).ThrowsAsyncForAnyArgs(new IOException("disco lleno"));

        (await Sut().ExecuteAsync(new byte[] { 1 }, null)).Should().Be(PrintReceiveOutcome.NotStored);
    }
}
