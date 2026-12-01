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
    }
}
