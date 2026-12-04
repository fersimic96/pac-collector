using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests.Network;

// C1 de la prueba del 27/11/2026: el OptiDist imprime al puerto 9100 y otros equipos
// al 631. La recepcion por impresion puede escuchar en mas de un puerto a la vez.
public class PrintExtraPortsTests
{
    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static (PrintConnector Connector, InMemorySampleRepository Samples) NewConnector(ushort main, params int[] extra)
    {
        var config = new AppConfig();
        config.General.PrintPort = main;
        config.General.PrintExtraPorts = extra.ToList();
        config.General.PrintReadTimeoutMs = 2000;
        config.General.PrintIdleGapMs = 300;
        config.General.ShutdownGraceMs = 500;
        var store = Substitute.For<IConfigStore>();
        store.Snapshot().Returns(config);

        var samples = new InMemorySampleRepository();
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        var processing = new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), samples, Substitute.For<IInstrumentRepository>(),
            raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        return (new PrintConnector(store, new ReceivePrintUseCase(processing)), samples);
    }

    // manda un informe "en crudo", como una impresora del puerto 9100
    private static async Task PrintTo(int port, string fixture)
    {
        var report = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await client.GetStream().WriteAsync(report);
        client.Client.Shutdown(SocketShutdown.Send);
    }

    private static async Task<int> WaitForSamples(InMemorySampleRepository samples, int expected)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && (int)await samples.CountAsync(new SampleQueryFilters()) < expected)
            await Task.Delay(50);
        return (int)await samples.CountAsync(new SampleQueryFilters());
    }

    [Fact]
    public async Task ReportsArriveThroughTheMainPort_AndThroughTheExtraOne()
    {
        var main = FreeTcpPort();
        var extra = FreeTcpPort();
        var (connector, samples) = NewConnector(main, extra);
        connector.Start();
        try
        {
            connector.Running.Should().BeTrue(connector.LastError);
            connector.Port.Should().Be(main);
            connector.ExtraPorts.Should().Equal(extra);

            await PrintTo(main, "optifzp_print_8076.bin");          // un equipo que imprime al puerto principal
            await PrintTo(extra, "optidist2_print_215003.bin");     // el OptiDist, al otro

            (await WaitForSamples(samples, 2)).Should().Be(2);
            var types = (await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Select(s => s.AnalyzerType);
            types.Should().BeEquivalentTo(["OptiFZP", "OptiDist"]);
        }
        finally
        {
            connector.Stop();
        }
    }

    [Fact]
    public void WithoutExtraPorts_OnlyTheMainOneIsOpen()
    {
        var main = FreeTcpPort();
        var (connector, _) = NewConnector(main);
        connector.Start();
        try
        {
            connector.Running.Should().BeTrue(connector.LastError);
            connector.ExtraPorts.Should().BeEmpty();
        }
        finally
        {
            connector.Stop();
        }
    }

    [Fact]
    public void IfAnExtraPortIsTaken_NothingStaysHalfOpen_AndTheErrorSaysWhichPort()
    {
        var main = FreeTcpPort();
        // otro programa ya tiene el puerto adicional
        var taken = new TcpListener(IPAddress.Any, 0);
        taken.Start();
        var extra = ((IPEndPoint)taken.LocalEndpoint).Port;
        try
        {
            var (connector, _) = NewConnector(main, extra);

            connector.Start();

            connector.Running.Should().BeFalse();
            connector.LastError.Should().Contain(extra.ToString());
            // el principal no quedo abierto: se puede volver a usar
            var again = new TcpListener(IPAddress.Any, main);
            var open = () => again.Start();
            open.Should().NotThrow("si la recepción no arrancó, no puede dejar un puerto tomado");
            again.Stop();
        }
        finally
        {
            taken.Stop();
        }
    }

    [Fact]
    public void ARepeatedPort_IsOpenedOnce()
    {
        var main = FreeTcpPort();
        var extra = FreeTcpPort();
        var (connector, _) = NewConnector(main, extra, extra, main);
        connector.Start();
        try
        {
            connector.Running.Should().BeTrue(connector.LastError);
            connector.ExtraPorts.Should().Equal(extra);
        }
        finally
        {
            connector.Stop();
        }
    }

    // ── lo que no se deja guardar ───────────────────────────────────────────

    [Fact]
    public void ValidExtraPorts_HaveNoProblems()
    {
        var config = new AppConfig();
        config.General.PrintExtraPorts = [9100, 9101];

        config.Validate().Should().BeEmpty();
    }

    [Theory]
    [InlineData(new[] { 0 }, "no es un puerto válido")]
    [InlineData(new[] { 70000 }, "no es un puerto válido")]
    [InlineData(new[] { 631 }, "ya es el puerto de impresión principal")]
    [InlineData(new[] { 9980 }, "es el puerto de recepción por red")]
    [InlineData(new[] { 9100, 9100 }, "repetido")]
    [InlineData(new[] { 9100, 9101, 9102, 9103, 9104, 9105, 9106, 9107, 9108 }, "hasta 8 puertos")]
    public void BadExtraPorts_AreRejected_SayingWhy(int[] ports, string expected)
    {
        var config = new AppConfig();
        config.General.PrintExtraPorts = ports.ToList();

        config.Validate().Should().Contain(e => e.Contains(expected));
    }

    [Fact]
    public void ChangingTheExtraPorts_RestartsThePrintReception()
    {
        var store = Substitute.For<IConfigStore>();
        var current = new AppConfig();
        store.Snapshot().Returns(current);
        var listeners = Substitute.For<IListenerControl>();
        listeners.PrintRunning.Returns(true);
        var changed = new AppConfig();
        changed.General.PrintExtraPorts = [9100];

        new UpdateConfigUseCase(store, listeners).Execute(changed).Ok.Should().BeTrue();

        listeners.Received(1).StopPrint();
        listeners.Received(1).StartPrint();
    }

    [Fact]
    public void SavingTheSameExtraPorts_DoesNotRestartAnything()
    {
        var store = Substitute.For<IConfigStore>();
        var current = new AppConfig();
        current.General.PrintExtraPorts = [9100];
        store.Snapshot().Returns(current);
        var listeners = Substitute.For<IListenerControl>();
        listeners.PrintRunning.Returns(true);
        var same = new AppConfig();
        same.General.PrintExtraPorts = [9100];

        new UpdateConfigUseCase(store, listeners).Execute(same);

        listeners.DidNotReceive().StopPrint();
    }
}
