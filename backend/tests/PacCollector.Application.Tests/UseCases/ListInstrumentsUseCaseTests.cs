using FluentAssertions;
using NSubstitute;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Tests.UseCases;

public class ListInstrumentsUseCaseTests
{
    [Fact]
    public async Task Execute_MapsEntitiesToDtos()
    {
        var repo = Substitute.For<IInstrumentRepository>();
        var now = DateTimeOffset.UtcNow;
        var instrument = Instrument.NewDiscovered(
            AnalyzerSerial.Create("2125"), "OptiPMD", "192.168.50.10", now);
        repo.ListAllAsync(Arg.Any<CancellationToken>())
            .Returns(new List<Instrument> { instrument });
        var sut = new ListInstrumentsUseCase(repo, TimeProvider.System, TestConfig.Default());

        var result = await sut.ExecuteAsync();

        result.Should().HaveCount(1);
        result[0].Serial.Should().Be("2125");
        result[0].AnalyzerType.Should().Be("OptiPMD");
        result[0].LastIp.Should().Be("192.168.50.10");
        result[0].Enabled.Should().BeTrue();
        result[0].Connection.Should().Be("lims_ethernet");
    }

    [Fact]
    public async Task TellsHowManySamplesOfEachInstrument_AreStillWaitingForTheirFolder()
    {
        var repo = Substitute.For<IInstrumentRepository>();
        var now = DateTimeOffset.UtcNow;
        repo.ListAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Instrument>
        {
            Instrument.NewDiscovered(AnalyzerSerial.Create("15003"), "OptiDist", null, now),
            Instrument.NewDiscovered(AnalyzerSerial.Create("05593"), "OptiDist", null, now),
        });
        var samples = Substitute.For<ISampleRepository>();
        samples.CountAwaitingFolderAsync(Arg.Any<CancellationToken>()).Returns(new Dictionary<string, int> { ["15003"] = 3 });
        var sut = new ListInstrumentsUseCase(repo, TimeProvider.System, TestConfig.Default(), samples: samples);

        var result = await sut.ExecuteAsync();

        result.Single(i => i.Serial == "15003").WaitingForFolder.Should().Be(3);
        result.Single(i => i.Serial == "05593").WaitingForFolder.Should().Be(0, "no tiene ninguna esperando");
    }

    [Fact]
    public async Task Execute_EmptyRepo_ReturnsEmptyList()
    {
        var repo = Substitute.For<IInstrumentRepository>();
        repo.ListAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Instrument>());

        var result = await new ListInstrumentsUseCase(repo, TimeProvider.System, TestConfig.Default()).ExecuteAsync();

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Online_IsComputedHere_FromLastSeen()
    {
        var now = DateTimeOffset.UtcNow;
        var recent = Instrument.NewDiscovered(AnalyzerSerial.Create("1"), "OptiPMD", null, now.AddSeconds(-10));
        var old = Instrument.NewDiscovered(AnalyzerSerial.Create("2"), "OptiPMD", null, now.AddMinutes(-10));
        var repo = Substitute.For<IInstrumentRepository>();
        repo.ListAllAsync(Arg.Any<CancellationToken>()).Returns(new List<Instrument> { recent, old });

        var result = await new ListInstrumentsUseCase(repo, TimeProvider.System, TestConfig.Default()).ExecuteAsync();

        result.Single(i => i.Serial == "1").Online.Should().BeTrue();
        result.Single(i => i.Serial == "2").Online.Should().BeFalse();
    }
}

public class SaveInstrumentUseCaseTests
{
    private readonly IInstrumentRepository _repo = Substitute.For<IInstrumentRepository>();

    private readonly IListenerControl _listeners = Substitute.For<IListenerControl>();

    private SaveInstrumentUseCase Sut() => new(_repo, TimeProvider.System, _listeners, TestConfig.Default());

    [Fact]
    public async Task NewSerial_WithType_CreatesTheInstrument()
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput(
            "D-100", AnalyzerType: "OptiDist", Alias: "Destilador 1", Connection: "poll", Notes: "Sala 2"));

        result.Ok.Should().BeTrue();
        result.Created.Should().BeTrue();
        result.Instrument!.Connection.Should().Be("poll");
        result.Instrument.Online.Should().BeFalse("todavia no se lo vio nunca");
        await _repo.Received(1).SaveAsync(
            Arg.Is<Instrument>(i => i.Serial.AsString == "D-100" && i.Alias == "Destilador 1" && i.Notes == "Sala 2"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NewSerial_WithoutType_IsRejected()
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput("D-100"));

        result.Ok.Should().BeFalse();
        await _repo.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task ExistingInstrument_OnlyTheGivenFieldsChange()
    {
        var existing = Instrument.NewDiscovered(AnalyzerSerial.Create("2125"), "OptiPMD", "10.0.0.1", DateTimeOffset.UtcNow);
        existing.SetAlias("PMD");
        _repo.FindBySerialAsync("2125", Arg.Any<CancellationToken>()).Returns(existing);

        var result = await Sut().ExecuteAsync(new SaveInstrumentInput("2125", Enabled: false));

        result.Ok.Should().BeTrue();
        result.Created.Should().BeFalse();
        existing.Enabled.Should().BeFalse();
        existing.Alias.Should().Be("PMD");
        existing.AnalyzerType.Should().Be("OptiPMD");
        existing.LastIp.Should().Be("10.0.0.1");
    }

    [Theory]
    [InlineData("", "OptiPMD", null)]
    [InlineData("a/b", "OptiPMD", null)]
    [InlineData("2125", "OptiPMD", "bluetooth")]
    public async Task InvalidData_IsRejected(string serial, string type, string? connection)
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput(serial, AnalyzerType: type, Connection: connection));

        result.Ok.Should().BeFalse();
        await _repo.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }

    [Fact]
    public async Task PollData_IsSaved_AndThePollIsRefreshed()
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput(
            "15003", AnalyzerType: "OptiDist", Connection: "poll", Ip: "192.168.1.30",
            PollPort: 8825, PollIntervalMs: 2000, PollReadResults: true));

        result.Ok.Should().BeTrue();
        result.Instrument!.PollReadResults.Should().BeTrue();
        result.Instrument.PollIntervalMs.Should().Be(2000);
        result.Instrument.LastIp.Should().Be("192.168.1.30");
        _listeners.Received(1).RefreshPoll();
    }

    [Fact]
    public async Task ReadResults_IsOffUnlessSomeoneTurnsItOn()
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput("15003", AnalyzerType: "OptiDist", Connection: "poll"));

        result.Instrument!.PollReadResults.Should().BeFalse();
        result.Instrument.PollAckResults.Should().BeFalse("confirmarle resultados al equipo tambien viene apagado");
    }

    [Fact]
    public async Task ConfirmingResults_IsSaved_AndThePollIsRefreshed()
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput(
            "100164", AnalyzerType: "OptiFlash", Connection: "poll", Ip: "192.168.1.111",
            PollReadResults: true, PollAckResults: true));

        result.Ok.Should().BeTrue();
        result.Instrument!.PollAckResults.Should().BeTrue();
        _listeners.Received(1).RefreshPoll();
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(70000, 1000)]
    [InlineData(8825, 50)]
    public async Task PollData_OutOfRange_IsRejected(int port, int interval)
    {
        var result = await Sut().ExecuteAsync(new SaveInstrumentInput(
            "15003", AnalyzerType: "OptiDist", PollPort: port, PollIntervalMs: interval));

        result.Ok.Should().BeFalse();
        await _repo.DidNotReceiveWithAnyArgs().SaveAsync(default!, default);
    }
}

// una configuracion con los valores de fabrica, para los casos de uso que la leen
internal static class TestConfig
{
    public static IConfigStore Default(Action<PacCollector.Domain.Config.AppConfig>? change = null)
    {
        var config = new PacCollector.Domain.Config.AppConfig();
        change?.Invoke(config);
        var store = Substitute.For<IConfigStore>();
        store.Snapshot().Returns(_ => config.Clone());
        return store;
    }
}
