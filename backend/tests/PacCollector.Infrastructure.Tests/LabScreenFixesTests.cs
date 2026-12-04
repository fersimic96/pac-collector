using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Network.Poll;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Platform;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests;

// Arreglos de indicadores y pantallas que salieron de la prueba con equipos
// reales del 27/11/2026 (seccion B de Planificaciones.md). Aca esta la parte
// del backend:
//   B1  "en linea" no era confiable
//   B4  la pantalla Logs empezaba vacia y no mostraba las conexiones (hallazgo 8.1)
//   B6  la direccion de cada equipo figuraba como la interna de Docker
public class LabScreenFixesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static IConfigStore Config()
    {
        var store = Substitute.For<IConfigStore>();
        store.Snapshot().Returns(_ => new AppConfig());
        return store;
    }

    private static Instrument Polled(string serial, string? ip = "192.168.1.113")
    {
        // cargado a mano: nunca mando nada, asi que "ultima vez visto" esta en el origen del tiempo
        var instrument = new Instrument(AnalyzerSerial.Create(serial), "OptiDist", ip, null, Now, DateTimeOffset.UnixEpoch, null, 0, true);
        instrument.Connection = InstrumentConnection.Poll;
        return instrument;
    }

    private static PollDeviceStatus Status(string serial, bool connected, string? error = null)
        => new(serial, "192.168.1.113", connected, error, connected ? Now : null, "Idle", false, null, null);

    private static async Task<IReadOnlyList<Application.Dtos.InstrumentOutputDto>> List(
        IEnumerable<Instrument> instruments, IEnumerable<PollDeviceStatus>? polls = null, IHostInfo? host = null)
    {
        var repo = Substitute.For<IInstrumentRepository>();
        repo.ListAllAsync(Arg.Any<CancellationToken>()).Returns(instruments.ToList());
        var listeners = Substitute.For<IListenerControl>();
        listeners.PollDevices.Returns((polls ?? Array.Empty<PollDeviceStatus>()).ToList());
        return await new ListInstrumentsUseCase(repo, TimeProvider.System, Config(), listeners, host).ExecuteAsync();
    }

    // ── B1: en linea ────────────────────────────────────────────────────────

    [Fact]
    public async Task B1_AnInstrumentThatAnswersThePoll_IsOnline_EvenIfItNeverSentAnything()
    {
        var list = await List(new[] { Polled("15003") }, new[] { Status("15003", connected: true) });

        list.Single().Online.Should().BeTrue("está contestando la consulta; antes figuraba fuera de línea");
        list.Single().LastSeenAt.Should().BeCloseTo(Now, TimeSpan.FromSeconds(5), "la última actividad es la última respuesta");
    }

    [Fact]
    public async Task B1_AnInstrumentThatStoppedAnswering_IsNotOnline()
    {
        var list = await List(new[] { Polled("15003") }, new[] { Status("15003", connected: false, error: "Connection refused") });

        list.Single().Online.Should().BeFalse();
    }

    [Fact]
    public async Task B1_AnInstrumentThatSends_KeepsTheOldRule()
    {
        var recent = Instrument.NewDiscovered(AnalyzerSerial.Create("1"), "OptiPMD", "192.168.1.20", Now.AddSeconds(-10));
        var old = Instrument.NewDiscovered(AnalyzerSerial.Create("2"), "OptiPMD", "192.168.1.21", Now.AddMinutes(-10));

        var list = await List(new[] { recent, old });

        list.Single(i => i.Serial == "1").Online.Should().BeTrue();
        list.Single(i => i.Serial == "2").Online.Should().BeFalse();
    }

    [Fact]
    public async Task B1_AConnection_CountsAsASignOfLife()
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        var markSeen = new MarkInstrumentSeenUseCase(instruments, Substitute.For<IEventBus>(), TimeProvider.System, Substitute.For<IHostInfo>());

        await markSeen.ExecuteAsync("192.168.1.17");

        await instruments.Received(1).TouchByIpAsync("192.168.1.17", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task B1_AnEmptyConnection_LikeTheOptiFuelOpensEverySixSeconds_MarksTheInstrumentSeen()
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        var markSeen = new MarkInstrumentSeenUseCase(instruments, Substitute.For<IEventBus>(), TimeProvider.System, Substitute.For<IHostInfo>());
        var processing = new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), new InMemorySampleRepository(), instruments,
            Substitute.For<IRawMessageStore>(), Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = new TcpServer(new IPEndPoint(IPAddress.Loopback, port), new ReceiveSampleUseCase(processing), markSeen: markSeen);
        using var cts = new CancellationTokenSource();
        var run = server.RunAsync(listener, cts.Token);
        try
        {
            // el equipo abre la conexion y la cierra sin mandar nada
            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, port);
                client.Client.Shutdown(SocketShutdown.Both);
            }

            await WaitUntil(() => instruments.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IInstrumentRepository.TouchByIpAsync)));
            await instruments.Received().TouchByIpAsync("127.0.0.1", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            cts.Cancel();
            try { await run; } catch (OperationCanceledException) { }
        }
    }

    // ── B1 y B6: la direccion interna de Docker ─────────────────────────────

    private static IHostInfo DockerDesktop()
    {
        var host = Substitute.For<IHostInfo>();
        host.InContainer().Returns(true);
        host.IsSharedSourceAddress("172.19.0.1").Returns(true);
        return host;
    }

    [Fact]
    public async Task B1_ABeaconFromTheSharedDockerAddress_MarksNobody()
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        var bus = Substitute.For<IEventBus>();

        await new HandleBeaconUseCase(bus, instruments, TimeProvider.System, DockerDesktop()).ExecuteAsync("172.19.0.1");

        await instruments.DidNotReceiveWithAnyArgs().TouchByIpAsync(default!, default, default);
        bus.Received(1).Publish(Arg.Any<DomainEvent.BeaconReceived>());
    }

    [Fact]
    public async Task B1_AConnectionFromTheSharedDockerAddress_MarksNobody()
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        var markSeen = new MarkInstrumentSeenUseCase(instruments, Substitute.For<IEventBus>(), TimeProvider.System, DockerDesktop());

        (await markSeen.ExecuteAsync("172.19.0.1")).Should().Be(0);

        await instruments.DidNotReceiveWithAnyArgs().TouchByIpAsync(default!, default, default);
    }

    [Fact]
    public async Task B6_TheSharedDockerAddress_IsNotShownAsTheInstrumentsAddress()
    {
        var fuel = Instrument.NewDiscovered(AnalyzerSerial.Create("23I-0256"), "OptiFuel", "172.19.0.1", Now);
        var dist = Polled("15003");

        var list = await List(new[] { fuel, dist }, host: DockerDesktop());

        var shown = list.Single(i => i.Serial == "23I-0256");
        shown.LastIp.Should().BeNull();
        shown.AddressUnavailable.Should().BeTrue();
        var real = list.Single(i => i.Serial == "15003");
        real.LastIp.Should().Be("192.168.1.113");
        real.AddressUnavailable.Should().BeFalse();
    }

    [Fact]
    public async Task B6_AnInstrumentSeenThroughDocker_WithNoAddress_SaysWhy()
    {
        // asi queda ahora un equipo que llega por la direccion compartida: visto, y sin direccion
        var fuel = Instrument.NewDiscovered(AnalyzerSerial.Create("23I-0256"), "OptiFuel", null, Now);
        // uno cargado a mano que todavia no mando nada no tiene direccion por otro motivo
        var byHand = new Instrument(AnalyzerSerial.Create("9999"), "OptiPMD", null, null, Now, DateTimeOffset.UnixEpoch, null, 0, true);

        var list = await List(new[] { fuel, byHand }, host: DockerDesktop());

        list.Single(i => i.Serial == "23I-0256").AddressUnavailable.Should().BeTrue();
        list.Single(i => i.Serial == "9999").AddressUnavailable.Should().BeFalse();
    }

    [Fact]
    public async Task B6_ANewInstrument_IsNotStoredWithTheSharedDockerAddress()
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        var processing = new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), new InMemorySampleRepository(), instruments,
            raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System, DockerDesktop());
        var report = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optifzp_print_8076.bin"));

        (await processing.ProcessPrintMessageAsync(report, "172.19.0.1")).Should().BeTrue();

        await instruments.Received(1).UpsertOnContactAsync(
            Arg.Is<Instrument>(i => i.Serial.AsString == "8076" && i.LastIp == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void B6_OutsideAContainer_NoAddressIsShared()
    {
        // este test corre dentro de un contenedor cuando se usa Docker, y fuera cuando no:
        // en los dos casos, una direccion que no es la puerta de enlace no es compartida
        var host = new HostInfo();

        host.IsSharedSourceAddress("192.168.1.113").Should().BeFalse();
        host.IsSharedSourceAddress(null).Should().BeFalse();
        host.IsSharedSourceAddress("").Should().BeFalse();
    }

    // ── B4: el registro de actividad ────────────────────────────────────────

    [Fact]
    public void B4_TheActivityLog_KeepsTheLastLines_InOrder()
    {
        var log = new InMemoryActivityLog(capacity: 3);
        foreach (var n in Enumerable.Range(1, 5)) log.Add("info", $"línea {n}");

        var all = log.ListAfter(0, 100);

        all.Select(e => e.Text).Should().Equal("línea 3", "línea 4", "línea 5");
        all.Select(e => e.Id).Should().Equal(3, 4, 5);
    }

    [Fact]
    public void B4_TheScreenAsksOnlyForWhatItDoesNotHave()
    {
        var log = new InMemoryActivityLog();
        log.Add("info", "uno");
        log.Add("error", "dos", detail: "IOException: disco lleno");
        log.Add("ok", "tres");

        var fresh = log.ListAfter(afterId: 1, limit: 100);

        fresh.Select(e => e.Text).Should().Equal("dos", "tres");
        fresh[0].Level.Should().Be("error");
        fresh[0].Detail.Should().Be("IOException: disco lleno");
        log.ListAfter(3, 100).Should().BeEmpty();
    }

    [Fact]
    public void B4_AfterARestart_TheScreenGetsEverything()
    {
        var log = new InMemoryActivityLog();
        log.Add("info", "arranque");

        // la pantalla tenia la linea 250 del programa anterior
        log.ListAfter(afterId: 250, limit: 100).Select(e => e.Text).Should().Equal("arranque");
    }

    [Fact]
    public void B4_WithALimit_TheNewestLinesWin()
    {
        var log = new InMemoryActivityLog();
        foreach (var n in Enumerable.Range(1, 10)) log.Add("info", $"línea {n}");

        log.ListAfter(0, 2).Select(e => e.Text).Should().Equal("línea 9", "línea 10");
    }

    [Fact]
    public async Task B4_AnInstrumentThatIsOff_DoesNotFillTheLog()
    {
        // un puerto donde no contesta nadie
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();

        var lines = new List<(string Text, NetLogLevel Level)>();
        var poller = new DevicePoller(
            new OptiDistPollProtocol(),
            new PollDevice("15003", "127.0.0.1", port, ReadResults: false, IntervalMs: 200),
            connectTimeoutMs: 500, receiveTimeoutMs: 500, reconnectDelayMs: 200,
            onResult: (_, _, _) => Task.FromResult(PacCollector.Application.Services.ProcessOutcome.Saved),
            state: new PollDeviceState("15003", "127.0.0.1", null),
            log: (text, level) => { lock (lines) lines.Add((text, level)); });

        using var cts = new CancellationTokenSource();
        var run = poller.RunAsync(cts.Token);
        await WaitUntil(() => { lock (lines) return lines.Count(l => l.Text.Contains("reintento")) >= 3; });
        cts.Cancel();
        await run;

        List<(string Text, NetLogLevel Level)> seen;
        lock (lines) seen = lines.ToList();
        seen.Count(l => l.Level == NetLogLevel.Warn).Should().Be(1, "el mismo error se avisa una vez, no en cada reintento");
        seen.Count(l => l.Level == NetLogLevel.Info).Should().Be(1, "\"conectando\" se informa la primera vez");
        seen.Count(l => l.Level == NetLogLevel.Debug).Should().BeGreaterThanOrEqualTo(4);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("no pasó lo esperado en 10 segundos");
            await Task.Delay(50);
        }
    }
}
