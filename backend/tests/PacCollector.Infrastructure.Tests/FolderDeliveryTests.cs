using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Persistence;

namespace PacCollector.Infrastructure.Tests;

// Las muestras que llegan cuando el equipo todavia no tiene carpeta destino quedan
// esperando, y bajan cuando se la configura. Aca se prueba la bajada: el orden, que
// cada equipo va por su lado, que pasa si falla y que no se manda nada dos veces.
public class FolderDeliveryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    // La carpeta destino, de mentira: anota que muestras bajaron y en que orden. Se le
    // dice que equipos tienen carpeta, con que muestra falla y cuales no llevan archivo.
    private sealed class FakeFolder : IFileWriter
    {
        public readonly List<string> Written = new();
        public readonly HashSet<string> SerialsWithFolder = new(StringComparer.Ordinal);
        public readonly HashSet<string> NoFileFor = new(StringComparer.Ordinal);
        public string? FailOn;

        public Task WriteSampleArtifactsAsync(Sample sample, CancellationToken ct = default) => Task.CompletedTask;

        public Task<FolderWriteResult> WriteToFolderAsync(Sample sample, CancellationToken ct = default)
        {
            if (!SerialsWithFolder.Contains(sample.Serial.AsString)) return Task.FromResult(FolderWriteResult.NoFolder);
            if (sample.SampleIdentifier == FailOn) throw new IOException("sin permiso");
            if (NoFileFor.Contains(sample.SampleIdentifier)) return Task.FromResult(FolderWriteResult.NotApplicable);
            Written.Add($"{sample.Serial.AsString}/{sample.SampleIdentifier}/{sample.Operator}");
            return Task.FromResult(FolderWriteResult.Written);
        }

        public Task<UnknownPayloadSaved> WriteUnknownPayloadAsync(
            ReadOnlyMemory<byte> raw, string? analyzerType, string? sourceIp, string reason,
            DateTimeOffset receivedAt, CancellationToken ct = default)
            => Task.FromResult(new UnknownPayloadSaved("no se usa"));
    }

    private sealed class Lab
    {
        public readonly InMemorySampleRepository Samples = new();
        public readonly FakeFolder Folder = new();
        public readonly IEventBus Events = Substitute.For<IEventBus>();
        public readonly SampleProcessingService Processing;
        public readonly DeliverWaitingSamplesUseCase Deliver;

        public Lab()
        {
            Processing = new SampleProcessingService(
                Substitute.For<IPluginRegistry>(), Samples, Substitute.For<IInstrumentRepository>(),
                Substitute.For<IRawMessageStore>(), Folder, Events, TimeProvider.System);
            Deliver = new DeliverWaitingSamplesUseCase(Samples, Processing, Events);
        }

        // una muestra que llega: se guarda y se exporta, como en el camino de la muestra
        public async Task<Sample> ArriveAsync(string serial, string sampleId, int minute)
        {
            var sample = new Sample
            {
                Uuid = $"{serial}-{sampleId}",
                Serial = AnalyzerSerial.Create(serial),
                AnalyzerType = "OptiDist",
                SampleIdentifier = sampleId,
                Operator = "GIANI",
                Curve = DistillationCurve.Empty(),
                ReceivedAt = T0.AddMinutes(minute),
            };
            await Samples.SaveReceivedSampleAsync(sample);
            await Processing.ExportAsync(sample);
            return sample;
        }

        public SampleFolderState StateOf(Sample sample) => Samples.FolderStateOf(sample.Uuid).State;
    }

    [Fact]
    public async Task SamplesThatArriveBeforeTheFolder_Wait_AndGoDownWhenItIsSet()
    {
        var lab = new Lab();

        // 1) el equipo se conecta y manda dos muestras; todavia no tiene carpeta
        var first = await lab.ArriveAsync("15003", "D1", 1);
        var second = await lab.ArriveAsync("15003", "D2", 2);
        lab.Folder.Written.Should().BeEmpty();
        lab.StateOf(first).Should().Be(SampleFolderState.Waiting);
        lab.StateOf(second).Should().Be(SampleFolderState.Waiting);

        // 2) y 3) se configura la carpeta: bajan las dos que estaban esperando
        lab.Folder.SerialsWithFolder.Add("15003");
        var result = await lab.Deliver.ExecuteAsync("15003");

        result.Should().Be(new FolderDeliveryResult("15003", Written: 2, Failed: 0, Remaining: 0, Error: null));
        lab.Folder.Written.Should().Equal("15003/D1/GIANI", "15003/D2/GIANI");
        lab.StateOf(first).Should().Be(SampleFolderState.Written);
        lab.StateOf(second).Should().Be(SampleFolderState.Written);

        // 4) desde ahi, cada muestra nueva va sola a la carpeta
        var third = await lab.ArriveAsync("15003", "D3", 3);
        lab.Folder.Written.Should().Equal("15003/D1/GIANI", "15003/D2/GIANI", "15003/D3/GIANI");
        lab.StateOf(third).Should().Be(SampleFolderState.Written);
    }

    [Fact]
    public async Task TheyGoDown_OldestFirst()
    {
        var lab = new Lab();
        // llegan desordenadas respecto de como quedaron guardadas
        await lab.ArriveAsync("15003", "tercera", 30);
        await lab.ArriveAsync("15003", "primera", 10);
        await lab.ArriveAsync("15003", "segunda", 20);
        lab.Folder.SerialsWithFolder.Add("15003");

        await lab.Deliver.ExecuteAsync("15003");

        lab.Folder.Written.Should().Equal("15003/primera/GIANI", "15003/segunda/GIANI", "15003/tercera/GIANI");
    }

    [Fact]
    public async Task EachInstrument_GoesItsOwnWay()
    {
        var lab = new Lab();
        var dist = await lab.ArriveAsync("15003", "D1", 1);
        var fuel = await lab.ArriveAsync("23I-0256", "TK112", 2);
        var flash = await lab.ArriveAsync("100164", "F1", 3);

        // se configura solo la carpeta del OptiDist
        lab.Folder.SerialsWithFolder.Add("15003");
        await lab.Deliver.ExecuteAsync("15003");

        lab.Folder.Written.Should().Equal("15003/D1/GIANI");
        lab.StateOf(dist).Should().Be(SampleFolderState.Written);
        lab.StateOf(fuel).Should().Be(SampleFolderState.Waiting, "todavia no se le configuro la carpeta");
        lab.StateOf(flash).Should().Be(SampleFolderState.Waiting);
        (await lab.Samples.CountAwaitingFolderAsync()).Keys.Should().BeEquivalentTo("23I-0256", "100164");

        // despues la del OptiFuel: baja la suya y nada mas
        lab.Folder.SerialsWithFolder.Add("23I-0256");
        await lab.Deliver.ExecuteAsync("23I-0256");

        lab.Folder.Written.Should().Equal("15003/D1/GIANI", "23I-0256/TK112/GIANI");
        lab.StateOf(flash).Should().Be(SampleFolderState.Waiting);
    }

    [Fact]
    public async Task WithoutAFolder_NothingGoesDown_AndNothingIsAnnounced()
    {
        var lab = new Lab();
        var sample = await lab.ArriveAsync("15003", "D1", 1);

        var result = await lab.Deliver.ExecuteAsync("15003");

        result.Should().Be(new FolderDeliveryResult("15003", 0, 0, Remaining: 1, null));
        lab.StateOf(sample).Should().Be(SampleFolderState.Waiting);
        lab.Events.DidNotReceive().Publish(Arg.Any<DomainEvent.FolderDeliveryFinished>());

        // y un equipo que no tiene nada esperando
        (await lab.Deliver.ExecuteAsync("9999")).Should().Be(FolderDeliveryResult.Nothing("9999"));
    }

    [Fact]
    public async Task ItStopsAtTheFirstFailure_TheRestKeepWaiting_AndGoDownOnceItIsFixed()
    {
        var lab = new Lab();
        var one = await lab.ArriveAsync("15003", "D1", 1);
        var two = await lab.ArriveAsync("15003", "D2", 2);
        var three = await lab.ArriveAsync("15003", "D3", 3);
        lab.Folder.SerialsWithFolder.Add("15003");
        lab.Folder.FailOn = "D2";

        var result = await lab.Deliver.ExecuteAsync("15003");

        result.Should().Be(new FolderDeliveryResult("15003", Written: 1, Failed: 1, Remaining: 2, Error: "sin permiso"));
        lab.Folder.Written.Should().Equal("15003/D1/GIANI");
        lab.StateOf(one).Should().Be(SampleFolderState.Written);
        lab.Samples.FolderStateOf(two.Uuid).Should().Be((SampleFolderState.Failed, "sin permiso"));
        lab.StateOf(three).Should().Be(SampleFolderState.Waiting, "no se insiste con las que siguen si la carpeta no anda");
        lab.Events.Received(1).Publish(new DomainEvent.FolderDeliveryFinished("15003", 1, 1, 2, "sin permiso"));
        lab.Events.Received(1).Publish(Arg.Is<DomainEvent.PersistenceFailed>(e => e.Stage == "write_folder" && e.SampleIdentifier == "D2"));

        // se arregla la carpeta y se vuelve a pedir: bajan las dos que faltaban, en orden
        lab.Folder.FailOn = null;
        var retry = await lab.Deliver.ExecuteAsync("15003");

        retry.Should().Be(new FolderDeliveryResult("15003", Written: 2, Failed: 0, Remaining: 0, Error: null));
        lab.Folder.Written.Should().Equal("15003/D1/GIANI", "15003/D2/GIANI", "15003/D3/GIANI");
        lab.StateOf(two).Should().Be(SampleFolderState.Written);
    }

    [Fact]
    public async Task AskingTwice_DoesNotSendAnythingTwice()
    {
        var lab = new Lab();
        await lab.ArriveAsync("15003", "D1", 1);
        await lab.ArriveAsync("15003", "D2", 2);
        lab.Folder.SerialsWithFolder.Add("15003");

        await lab.Deliver.ExecuteAsync("15003");
        var again = await lab.Deliver.ExecuteAsync("15003");

        again.Should().Be(FolderDeliveryResult.Nothing("15003"));
        lab.Folder.Written.Should().HaveCount(2);
        lab.Events.Received(1).Publish(Arg.Any<DomainEvent.FolderDeliveryFinished>());
    }

    [Fact]
    public async Task ChangingTheFolderLater_DoesNotSendAgainTheOnesAlreadyWritten()
    {
        var lab = new Lab();
        lab.Folder.SerialsWithFolder.Add("15003");
        var sample = await lab.ArriveAsync("15003", "D1", 1);   // tenia carpeta: bajo al llegar
        lab.StateOf(sample).Should().Be(SampleFolderState.Written);

        // se cambia la carpeta por otra y se pide la bajada
        var result = await lab.Deliver.ExecuteAsync("15003");

        result.Should().Be(FolderDeliveryResult.Nothing("15003"));
        lab.Folder.Written.Should().Equal("15003/D1/GIANI");
    }

    [Fact]
    public async Task ASampleResentWhileItWaits_GoesDownWithTheNewData()
    {
        var lab = new Lab();
        var sample = await lab.ArriveAsync("15003", "D1", 1);
        // el equipo la reenvia con un dato corregido mientras todavia espera carpeta
        await lab.Samples.ReplaceAsync(sample with { Operator = "SALCEDO" });
        lab.Folder.SerialsWithFolder.Add("15003");

        await lab.Deliver.ExecuteAsync("15003");

        lab.Folder.Written.Should().Equal("15003/D1/SALCEDO");
    }

    [Fact]
    public async Task ASampleWithNoFileInThatFormat_StopsWaiting_WithoutCountingAsWritten()
    {
        var lab = new Lab();
        var noFile = await lab.ArriveAsync("15003", "sin-archivo", 1);
        var normal = await lab.ArriveAsync("15003", "D2", 2);
        lab.Folder.SerialsWithFolder.Add("15003");
        lab.Folder.NoFileFor.Add("sin-archivo");

        var result = await lab.Deliver.ExecuteAsync("15003");

        result.Should().Be(new FolderDeliveryResult("15003", Written: 1, Failed: 0, Remaining: 0, Error: null));
        lab.StateOf(noFile).Should().Be(SampleFolderState.None);
        lab.StateOf(normal).Should().Be(SampleFolderState.Written);
    }

    [Fact]
    public async Task WhenItFinishes_ItAnnouncesHowManyWentDown()
    {
        var lab = new Lab();
        await lab.ArriveAsync("15003", "D1", 1);
        await lab.ArriveAsync("15003", "D2", 2);
        lab.Folder.SerialsWithFolder.Add("15003");

        await lab.Deliver.ExecuteAsync("15003");

        lab.Events.Received(1).Publish(new DomainEvent.FolderDeliveryFinished("15003", Written: 2, Failed: 0, Remaining: 0, Error: null));
    }
}
