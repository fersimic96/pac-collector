using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;

namespace PacCollector.Infrastructure.Tests.Network;

// el conector de red con sockets de verdad, en puertos libres de la maquina
public class LimsConnectorTests
{
    private sealed class FixedConfig : IConfigStore
    {
        private readonly AppConfig _config;
        public FixedConfig(AppConfig config) => _config = config;
        public event EventHandler<AppConfig>? Changed { add { } remove { } }
        public AppConfig Snapshot() => _config.Clone();
        public void Replace(AppConfig newConfig) => throw new NotSupportedException();
        public AppConfig Update(Action<AppConfig> change) => throw new NotSupportedException();
    }

    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static ushort FreeUdpPort()
    {
        using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return (ushort)((IPEndPoint)u.Client.LocalEndPoint!).Port;
    }

    private readonly IRawMessageStore _raw = Substitute.For<IRawMessageStore>();

    private LimsEthernetConnector NewConnector(ushort tcpPort, ushort udpPort, int readTimeoutMs = 5000)
    {
        var cfg = new AppConfig();
        cfg.General.LimsTcpPort = tcpPort;
        cfg.General.LimsUdpPort = udpPort;
        cfg.General.LimsReadTimeoutMs = readTimeoutMs;
        cfg.General.SelectedIp = "127.0.0.1";

        var events = Substitute.For<IEventBus>();
        var instruments = Substitute.For<IInstrumentRepository>();
        var processing = new SampleProcessingService(
            Substitute.For<IPluginRegistry>(), Substitute.For<ISampleRepository>(), instruments,
            _raw, Substitute.For<IFileWriter>(), events, TimeProvider.System);

        return new LimsEthernetConnector(
            new FixedConfig(cfg),
            new HandleBeaconUseCase(events, instruments, TimeProvider.System),
            new ReceiveSampleUseCase(processing));
    }

    [Fact]
    public void WhenThePortIsTaken_ItDoesNotStart_AndSaysWhy()
    {
        var busy = new TcpListener(IPAddress.Any, 0);
        busy.Start();
        try
        {
            var port = (ushort)((IPEndPoint)busy.LocalEndpoint).Port;
            var connector = NewConnector(port, FreeUdpPort());

            connector.Start();

            connector.Running.Should().BeFalse("antes quedaba marcado como corriendo aunque el puerto no se hubiera abierto");
            connector.LastError.Should().NotBeNullOrEmpty();
        }
        finally { busy.Stop(); }
    }

    [Fact]
    public void StartsOnTheConfiguredPorts_AndStopsCleanly()
    {
        var tcp = FreeTcpPort();
        var udp = FreeUdpPort();
        var connector = NewConnector(tcp, udp);

        connector.Start();
        try
        {
            connector.Running.Should().BeTrue();
            connector.LastError.Should().BeNull();
            connector.TcpPort.Should().Be(tcp);
            connector.UdpPort.Should().Be(udp);
            connector.Start();   // arrancar de nuevo no hace nada
            connector.Running.Should().BeTrue();
        }
        finally { connector.Stop(); }

        connector.Running.Should().BeFalse();
        // el puerto quedo libre: se puede volver a arrancar
        connector.Start();
        connector.Running.Should().BeTrue();
        connector.Stop();
    }

    [Fact]
    public async Task ConnectionWithoutData_IsNotProcessed()
    {
        var tcp = FreeTcpPort();
        var connector = NewConnector(tcp, FreeUdpPort(), readTimeoutMs: 300);
        connector.Start();
        try
        {
            using (var client = new TcpClient())
            {
                await client.ConnectAsync(IPAddress.Loopback, tcp);
            }   // se cierra sin mandar nada, como la prueba de vida de algunos equipos

            await Task.Delay(800);

            await _raw.DidNotReceiveWithAnyArgs().StoreAsync(default, default, default!, default, default, default);
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task JsonWithoutTheFinalZeroByte_IsAnsweredWithoutWaitingForTheTimeout()
    {
        var tcp = FreeTcpPort();
        var connector = NewConnector(tcp, FreeUdpPort(), readTimeoutMs: 10_000);
        connector.Start();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, tcp);
            var stream = client.GetStream();
            var clock = Stopwatch.StartNew();

            // un objeto JSON completo, SIN el byte 0x00 al final y sin cerrar la conexion
            await stream.WriteAsync(Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"OptiNoExiste\",\"x\":{\"y\":\"}\"}}"));

            var buffer = new byte[256];
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var n = await stream.ReadAsync(buffer, cts.Token);
            clock.Stop();

            Encoding.UTF8.GetString(buffer, 0, n).Should().Contain("SaveCheckSum");
            clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "no hay que esperar los 10 segundos del tiempo de espera");
            await _raw.ReceivedWithAnyArgs(1).StoreAsync(default, default, default!, default, default, default);
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task Beacon_IsAnsweredWithTheConfiguredAddressAndTcpPort()
    {
        var tcp = FreeTcpPort();
        var udp = FreeUdpPort();
        var connector = NewConnector(tcp, udp);
        connector.Start();
        try
        {
            using var client = new UdpClient();
            await client.SendAsync(new byte[] { 0x01, 0x02, 0x03 }, new IPEndPoint(IPAddress.Loopback, udp));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var reply = await client.ReceiveAsync(cts.Token);

            Encoding.ASCII.GetString(reply.Buffer).Should().Be($"ACK 127.0.0.1 {tcp}");
        }
        finally { connector.Stop(); }
    }
}
