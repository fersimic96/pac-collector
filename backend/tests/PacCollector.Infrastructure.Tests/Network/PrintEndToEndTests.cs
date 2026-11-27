using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests.Network;

// Recepcion por impresion, de punta a punta: un informe real de cada equipo que
// figura como "hecho" entra por una conexion de verdad, por cada una de las dos
// formas de recibir, y termina guardado como muestra con el plugin que corresponde.
//
// Es el respaldo de la tabla de backend/documentacion/impresion-estado.md: cada
// fila marcada como hecha tiene aca su caso.
public class PrintEndToEndTests
{
    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public static IEnumerable<object[]> Cases()
    {
        foreach (var mode in new[] { "raw", "ipp" })
        {
            yield return new object[] { "optifzp_print_8076.bin", "OptiFZP", "8076", mode };
            yield return new object[] { "opticpp_print_8035.bin", "OptiCPP", "8035", mode };
            yield return new object[] { "optipmd_print_1216.bin", "OptiPMD", "1216", mode };
            yield return new object[] { "optidist2_print_215003.bin", "OptiDist2", "215003", mode };
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ARealReport_BecomesASample(string fixture, string expectedType, string expectedSerial, string mode)
    {
        var report = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        var samples = new InMemorySampleRepository();
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        var processing = new SampleProcessingService(
            PluginRegistryImpl.LoadBuiltin(), samples, Substitute.For<IInstrumentRepository>(),
            raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);

        var port = FreeTcpPort();
        var server = new PrintServer(new IPEndPoint(IPAddress.Loopback, port), new ReceivePrintUseCase(processing),
            readTimeoutMs: 2000, idleGapMs: 300);
        using var cts = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var run = server.RunAsync(listener, cts.Token);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            var stream = client.GetStream();
            if (mode == "ipp")
            {
                // un trabajo de impresion IPP: encabezado, fin de atributos y el documento
                var body = new byte[] { 0x01, 0x01, 0x00, 0x02, 0, 0, 0, 1, 0x03 }.Concat(report).ToArray();
                var head = System.Text.Encoding.ASCII.GetBytes(
                    $"POST /ipp HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Type: application/ipp\r\nContent-Length: {body.Length}\r\n\r\n");
                await stream.WriteAsync(head.Concat(body).ToArray());
            }
            else
            {
                await stream.WriteAsync(report);
                client.Client.Shutdown(SocketShutdown.Send);   // la impresora "en crudo" no espera respuesta
            }

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline && await samples.CountAsync(new SampleQueryFilters()) == 0)
                await Task.Delay(50);
        }
        finally
        {
            cts.Cancel();
            try { await run; } catch { /* se esta deteniendo */ }
        }

        var saved = (await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Should().ContainSingle().Subject;
        saved.AnalyzerType.Should().Be(expectedType);
        saved.Serial.AsString.Should().Be(expectedSerial);
    }
}
