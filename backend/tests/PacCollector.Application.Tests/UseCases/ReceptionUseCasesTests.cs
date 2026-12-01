using FluentAssertions;
using NSubstitute;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.UseCases;

public class GetServerStatusUseCaseTests
{
    // reloj fijo con una zona horaria elegida, para probar el corte del dia
    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;
        private readonly TimeZoneInfo _zone;

        public FixedClock(DateTimeOffset utcNow, TimeSpan offset)
        {
            _utcNow = utcNow;
            _zone = TimeZoneInfo.CreateCustomTimeZone("test", offset, "test", "test");
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
        public override TimeZoneInfo LocalTimeZone => _zone;
    }

    [Fact]
    public async Task SamplesToday_CountsFromLocalMidnight_NotUtcMidnight()
    {
        // 22:30 del 20/11 en Argentina (UTC-3) = 01:30 del 21/11 en UTC
        var clock = new FixedClock(new DateTimeOffset(2026, 11, 21, 1, 30, 0, TimeSpan.Zero), TimeSpan.FromHours(-3));
        var samples = Substitute.For<ISampleRepository>();
        var instruments = Substitute.For<IInstrumentRepository>();
        instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Instrument>());
        var listeners = Substitute.For<IListenerControl>();
        var sut = new GetServerStatusUseCase(new FakeConfigStore(), listeners, instruments, samples, clock);

        await sut.ExecuteAsync();

        // medianoche local del 20/11 = 03:00 UTC del 20/11
        var expected = new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.FromHours(-3));
        await samples.Received(1).CountReceivedSinceAsync(expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Status_TakesPortsAndRunningFromListenerControl()
    {
        var cfg = new AppConfig();
        cfg.General.SelectedIp = "192.168.1.10";
        cfg.General.PrintPort = 9100;
        var listeners = Substitute.For<IListenerControl>();
        listeners.LimsRunning.Returns(true);
        listeners.PrintRunning.Returns(false);
        listeners.LimsTcpPort.Returns((ushort)9980);
        listeners.LimsUdpPort.Returns((ushort)3000);
        var samples = Substitute.For<ISampleRepository>();
        samples.CountReceivedSinceAsync(Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(7UL);
        var instruments = Substitute.For<IInstrumentRepository>();
        instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Instrument>());

        var status = await new GetServerStatusUseCase(new FakeConfigStore(cfg), listeners, instruments, samples, TimeProvider.System)
            .ExecuteAsync();

        status.ServerIp.Should().Be("192.168.1.10");
        status.TcpPort.Should().Be(9980);
        status.UdpPort.Should().Be(3000);
        status.PrintPort.Should().Be(9100);
        status.Running.Should().BeTrue();
        status.PrintRunning.Should().BeFalse();
        status.SamplesToday.Should().Be(7);
        status.InstrumentsCount.Should().Be(0);
    }
}

public class AutoStartReceptionUseCaseTests
{
    private static (AutoStartReceptionUseCase sut, IListenerControl listeners) Build(bool autoStart, bool print)
    {
        var cfg = new AppConfig();
        cfg.General.AutoStartServer = autoStart;
        cfg.General.PrintServerEnabled = print;
        var listeners = Substitute.For<IListenerControl>();
        return (new AutoStartReceptionUseCase(new FakeConfigStore(cfg), listeners), listeners);
    }

    [Fact]
    public void AutoStartOff_StartsNothing()
    {
        var (sut, listeners) = Build(autoStart: false, print: true);
        sut.Execute();
        listeners.DidNotReceive().StartLims();
        listeners.DidNotReceive().StartPrint();
    }

    [Fact]
    public void AutoStartOn_StartsLims_AndPrintOnlyIfEnabled()
    {
        var (sut, listeners) = Build(autoStart: true, print: false);
        sut.Execute();
        listeners.Received(1).StartLims();
        listeners.DidNotReceive().StartPrint();

        var (sut2, listeners2) = Build(autoStart: true, print: true);
        sut2.Execute();
        listeners2.Received(1).StartLims();
        listeners2.Received(1).StartPrint();
    }
}

public class StartStopReceptionUseCaseTests
{
    [Fact]
    public void EachKind_CallsItsOwnListener()
    {
        var listeners = Substitute.For<IListenerControl>();

        new StartReceptionUseCase(listeners).Execute(ReceptionKind.Lims);
        new StartReceptionUseCase(listeners).Execute(ReceptionKind.Print);
        new StopReceptionUseCase(listeners).Execute(ReceptionKind.Lims);
        new StopReceptionUseCase(listeners).Execute(ReceptionKind.Print);

        listeners.Received(1).StartLims();
        listeners.Received(1).StartPrint();
        listeners.Received(1).StopLims();
        listeners.Received(1).StopPrint();
    }

    // B2: el boton "Iniciar consulta" de Equipos y la opcion "Consultar a los equipos" de
    // Configuracion son la misma cosa
    [Fact]
    public void StartingThePoll_IsRememberedInTheConfiguration()
    {
        var listeners = Substitute.For<IListenerControl>();
        listeners.PollRunning.Returns(true);
        var config = new FakeConfigStore();

        new StartReceptionUseCase(listeners, config).Execute(ReceptionKind.Poll).Should().BeNull();

        config.Snapshot().General.PollEnabled.Should().BeTrue("así vuelve a arrancar sola y guardar otro cambio no la detiene");
    }

    [Fact]
    public void StoppingThePoll_IsRememberedToo()
    {
        var listeners = Substitute.For<IListenerControl>();
        var config = new FakeConfigStore(new PacCollector.Domain.Config.AppConfig { General = { PollEnabled = true } });

        new StopReceptionUseCase(listeners, config).Execute(ReceptionKind.Poll);

        listeners.Received(1).StopPoll();
        config.Snapshot().General.PollEnabled.Should().BeFalse();
    }

    [Fact]
    public void IfThePollCannotStart_TheConfigurationIsNotChanged()
    {
        var listeners = Substitute.For<IListenerControl>();
        listeners.PollRunning.Returns(false);
        listeners.PollError.Returns("no hay equipos");
        var config = new FakeConfigStore();

        new StartReceptionUseCase(listeners, config).Execute(ReceptionKind.Poll).Should().Be("no hay equipos");

        config.Snapshot().General.PollEnabled.Should().BeFalse();
        config.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public void StartingTheOtherReceptions_DoesNotTouchTheConfiguration()
    {
        var listeners = Substitute.For<IListenerControl>();
        listeners.LimsRunning.Returns(true);
        listeners.PrintRunning.Returns(true);
        var config = new FakeConfigStore();

        new StartReceptionUseCase(listeners, config).Execute(ReceptionKind.Lims);
        new StartReceptionUseCase(listeners, config).Execute(ReceptionKind.Print);
        new StopReceptionUseCase(listeners, config).Execute(ReceptionKind.Lims);

        config.ReplaceCount.Should().Be(0);
    }
}
