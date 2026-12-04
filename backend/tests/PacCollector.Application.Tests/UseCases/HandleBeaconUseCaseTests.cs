using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.UseCases;

public class HandleBeaconUseCaseTests
{
    private readonly IEventBus _bus = Substitute.For<IEventBus>();
    private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();

    private HandleBeaconUseCase Sut() => new(_bus, _instruments, TimeProvider.System);

    [Fact]
    public async Task Execute_PublishesBeaconReceivedEvent()
    {
        await Sut().ExecuteAsync("192.168.1.10");

        _bus.Received(1).Publish(Arg.Is<DomainEvent.BeaconReceived>(e => e.Ip == "192.168.1.10"));
    }

    [Fact]
    public async Task Execute_MarksTheInstrumentWithThatAddressAsSeen()
    {
        await Sut().ExecuteAsync("192.168.1.10");

        await _instruments.Received(1).TouchByIpAsync("192.168.1.10", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_IfTheCatalogFails_DoesNotThrow()
    {
        _instruments.TouchByIpAsync(default!, default, default).ThrowsAsyncForAnyArgs(new IOException("base bloqueada"));

        var act = () => Sut().ExecuteAsync("192.168.1.10");

        await act.Should().NotThrowAsync();
    }
}
