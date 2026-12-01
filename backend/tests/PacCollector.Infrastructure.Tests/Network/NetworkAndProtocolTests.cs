using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;

namespace PacCollector.Infrastructure.Tests.Network;

// los arreglos de la seccion 2 del analisis ("red y protocolo")

public class ConnectionTrackerTests
{
    [Fact]
    public async Task Drain_WaitsForConnectionsInProgress()
    {
        var tracker = new ConnectionTracker();
        var finished = false;
        tracker.Run(async _ => { await Task.Delay(200); finished = true; });

        var cut = await tracker.DrainAsync(TimeSpan.FromSeconds(5));

        finished.Should().BeTrue("al detener se espera a la conexión que estaba guardando");
        cut.Should().Be(0);
        tracker.ConnectionToken.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public async Task Drain_CutsWhatDoesNotFinishInTime()
    {
        var tracker = new ConnectionTracker();
        var cancelled = false;
        tracker.Run(async token =>
        {
            try { await Task.Delay(Timeout.Infinite, token); }
            catch (OperationCanceledException) { cancelled = true; }
        });

        var cut = await tracker.DrainAsync(TimeSpan.FromMilliseconds(100));

        cut.Should().Be(1);
        cancelled.Should().BeTrue();
    }

    [Fact]
    public async Task Drain_WithNothingInProgress_ReturnsAtOnce()
        => (await new ConnectionTracker().DrainAsync(TimeSpan.FromSeconds(30))).Should().Be(0);

    [Fact]
    public async Task FinishedConnections_AreForgotten()
    {
        var tracker = new ConnectionTracker();
        tracker.Run(_ => Task.CompletedTask);

        // la conexion se olvida en segundo plano: con la maquina cargada (otros tests en
        // paralelo) puede tardar mas de 100 ms, que era la espera fija de antes
        var limite = DateTime.UtcNow.AddSeconds(5);
        while (tracker.ActiveCount > 0 && DateTime.UtcNow < limite) await Task.Delay(20);

        tracker.ActiveCount.Should().Be(0);
    }
}

public class AnnouncedAddressTests
{
    private static readonly IPAddress Device = IPAddress.Parse("192.168.1.50");

    [Fact]
    public void ConfiguredAddress_Wins()
        => AnnouncedAddressCheck.Choose(" 192.168.1.10 ", IPAddress.Parse("10.0.0.3"), Device).Should().Be("192.168.1.10");

    [Fact]
    public void WithoutConfiguredAddress_TheOneFacingTheDeviceIsUsed()
        => AnnouncedAddressCheck.Choose(null, IPAddress.Parse("192.168.1.10"), Device).Should().Be("192.168.1.10");

    [Fact]
    public void LoopbackIsNeverAnnouncedToARealDevice()
    {
        AnnouncedAddressCheck.Choose(null, IPAddress.Loopback, Device).Should().BeNull("antes se le anunciaba 127.0.0.1");
        AnnouncedAddressCheck.Choose(null, null, Device).Should().BeNull();
    }

    [Fact]
    public void LoopbackIsFine_ForASimulatorOnThisMachine()
        => AnnouncedAddressCheck.Choose(null, IPAddress.Loopback, IPAddress.Loopback).Should().Be("127.0.0.1");

    [Fact]
    public void Check_AddressOfThisMachine_NoWarning()
        => AnnouncedAddressCheck.Check("192.168.1.10", new[] { "192.168.1.10", "10.0.0.3" }).Should().BeNull();

    [Fact]
    public void Check_NothingConfigured_NoWarning()
        => AnnouncedAddressCheck.Check(null, new[] { "192.168.1.10" }).Should().BeNull();

    [Fact]
    public void Check_AddressThatIsNotOfThisMachine_Warns()
        => AnnouncedAddressCheck.Check("192.168.1.99", new[] { "192.168.1.10" })
            .Should().Contain("192.168.1.99").And.Contain("no es de esta máquina");

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("no-es-una-ip")]
    public void Check_UselessAddress_Warns(string ip)
        => AnnouncedAddressCheck.Check(ip, new[] { "192.168.1.10" }).Should().NotBeNull();
}

public class IppRequestTests
{
    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static byte[] IppBody(ushort operation, string document)
        => new byte[] { 0x01, 0x01, (byte)(operation >> 8), (byte)operation, 0, 0, 0, 7 }
            .Concat(Encoding.ASCII.GetBytes(document)).ToArray();

    // manda las partes de un pedido, una por una, y devuelve el estado IPP de la respuesta y lo que se guardo
    private static async Task<(int Status, List<byte[]> Stored)> SendAsync(params byte[][] parts)
    {
        var stored = new List<byte[]>();
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(call =>
        {
            stored.Add(call.Arg<ReadOnlyMemory<byte>>().ToArray());
            return 1L;
        });
        var processing = new SampleProcessingService(
            Substitute.For<IPluginRegistry>(), Substitute.For<ISampleRepository>(), Substitute.For<IInstrumentRepository>(),
            raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        var port = FreeTcpPort();
        var server = new PrintServer(new IPEndPoint(IPAddress.Loopback, port), new ReceivePrintUseCase(processing), readTimeoutMs: 1500);
        using var cts = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var run = server.RunAsync(listener, cts.Token);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            var stream = client.GetStream();
            foreach (var part in parts)
            {
                await stream.WriteAsync(part);
                await stream.FlushAsync();
                await Task.Delay(60);
            }

            var response = new List<byte>();
            var buffer = new byte[2048];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            int n;
            while ((n = await stream.ReadAsync(buffer, timeout.Token)) > 0) response.AddRange(buffer[..n]);

            var all = response.ToArray();
            var bodyStart = PrintServer.IndexOfSubseq(response, "\r\n\r\n"u8.ToArray()) + 4;
            return ((all[bodyStart + 2] << 8) | all[bodyStart + 3], stored);
        }
        finally
        {
            cts.Cancel();
            try { await run; } catch { /* se esta deteniendo */ }
        }
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Chunk(byte[] data)
        => Ascii($"{data.Length:X}\r\n").Concat(data).Concat(Ascii("\r\n")).ToArray();

    [Fact]
    public async Task ReportSentInParts_WithoutDeclaredLength_ArrivesWhole()
    {
        var body = IppBody(IppRequest.PrintJob, new string('A', 3000) + "FIN DEL INFORME");

        var (status, stored) = await SendAsync(
            Ascii("POST /ipp HTTP/1.1\r\nContent-Type: application/ipp\r\nTransfer-Encoding: chunked\r\n\r\n"),
            Chunk(body[..100]),
            Chunk(body[100..2000]),
            Chunk(body[2000..]),
            Ascii("0\r\n\r\n"));

        status.Should().Be(0x0000);
        stored.Should().ContainSingle().Which.Should().Equal(body, "antes solo se procesaba lo que llegaba junto con el encabezado");
    }

    [Fact]
    public async Task ReportWithDeclaredLength_SentInSeveralPackets_ArrivesWhole()
    {
        var body = IppBody(IppRequest.PrintJob, new string('B', 5000));

        var (status, stored) = await SendAsync(
            Ascii($"POST /ipp HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r\n"),
            body[..1000],
            body[1000..]);

        status.Should().Be(0x0000);
        stored.Should().ContainSingle().Which.Should().Equal(body);
    }

    [Theory]
    [InlineData(0x000B)]   // preguntar por el estado de la impresora
    [InlineData(0x0004)]   // validar un trabajo
    [InlineData(0x000A)]   // preguntar por los trabajos
    public async Task PrinterQueries_AreAnswered_ButNotStoredAsReports(int operation)
    {
        var body = IppBody((ushort)operation, "attributes-charset utf-8");

        var (status, stored) = await SendAsync(Ascii($"POST /ipp HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r\n").Concat(body).ToArray());

        status.Should().Be(0x0000);
        stored.Should().BeEmpty("antes cada consulta dejaba un archivo en la carpeta de desconocidos");
    }

    [Fact]
    public async Task AReportSentAsThePlainBody_WithoutIppHeader_IsStored()
    {
        // hay equipos y herramientas que mandan el informe directamente como cuerpo del pedido.
        // No es una consulta reconocida: se guarda. Descartarlo seria perder un informe.
        var body = Encoding.ASCII.GetBytes("\u001b%-12345X@PJL\r\nOptiFZP Analyzer\r\nSample ID : LXV10\r\n");

        var (status, stored) = await SendAsync(Ascii($"POST /ipp HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r\n").Concat(body).ToArray());

        status.Should().Be(0x0000);
        stored.Should().ContainSingle().Which.Should().Equal(body);
    }

    [Fact]
    public async Task AnIppOperationThatIsNotKnown_IsStored_NotDiscarded()
    {
        var body = IppBody(0x4001, "operacion propia de un fabricante");

        var (_, stored) = await SendAsync(Ascii($"POST /ipp HTTP/1.1\r\nContent-Length: {body.Length}\r\n\r\n").Concat(body).ToArray());

        stored.Should().ContainSingle("ante la duda no se descarta nada");
    }

    [Fact]
    public async Task ReportLargerThanTheLimit_IsRejected_AndNothingIsStored()
    {
        var (status, stored) = await SendAsync(Ascii("POST /ipp HTTP/1.1\r\nContent-Length: 900000000\r\n\r\n"));

        status.Should().Be(0x0500);
        stored.Should().BeEmpty();
    }

    [Fact]
    public async Task ReportCutHalfway_IsNotStoredAsIfItWereComplete()
    {
        var body = IppBody(IppRequest.PrintJob, new string('C', 500));

        var (status, stored) = await SendAsync(
            Ascii($"POST /ipp HTTP/1.1\r\nContent-Length: {body.Length + 4000}\r\n\r\n"),
            body);

        status.Should().Be(0x0500, "el equipo tiene que mandarlo de nuevo");
        stored.Should().BeEmpty();
    }
}
