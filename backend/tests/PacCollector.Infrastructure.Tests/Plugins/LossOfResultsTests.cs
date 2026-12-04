using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Config;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Plugins;
using PacCollector.Infrastructure.Plugins.Builtin;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Tests.Plugins;

// los arreglos de la seccion 1 del analisis ("perdida de resultados") que tocan
// la lectura de mensajes e informes

public class NumbersInNetworkMessagesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    private static PacCollector.Domain.Entities.Sample Parse(string dataDictionary)
        => new PacFamilyPlugin(BuiltinSpecs.ForType("OptiPMD")).ParseMessage(
            Encoding.UTF8.GetBytes("{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"2125\"," + dataDictionary + "}}"),
            null, Now);

    [Fact]
    public void DecimalComma_IsRead()
    {
        var s = Parse("\"IBP\":\"142,7\",\"FBP\":\" 366,9 \",\"Recovered_0050\":\"232,5\"");

        s.Ibp.Should().Be(142.7);
        s.Fbp.Should().Be(366.9);
        s.Curve.Points.Should().ContainSingle().Which.TemperatureC.Should().Be(232.5);
        s.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void ValueThatIsNotANumber_IsKeptAsText_WithAWarning()
    {
        var s = Parse("\"IBP\":\"---\",\"FBP\":\"366.9\"");

        s.Ibp.Should().BeNull();
        s.Fbp.Should().Be(366.9);
        s.Extra["IBP"].Should().Be("---", "antes el valor se perdía: no era número y, por ser un campo reservado, tampoco se guardaba como texto");
        s.Warnings.Should().ContainSingle().Which.Should().Contain("IBP").And.Contain("---");
    }

    [Fact]
    public void EmptyValue_IsNotAWarning()
    {
        var s = Parse("\"IBP\":\"\",\"FBP\":\"366.9\"");

        s.Ibp.Should().BeNull();
        s.Warnings.Should().BeEmpty();
        s.Extra.Should().NotContainKey("IBP");
    }

    [Fact]
    public void OneBadCurvePoint_DoesNotEmptyTheWholeCurve()
    {
        var s = Parse("\"Recovered_0010\":\"180.1\",\"Recovered_0050\":\"sin dato\",\"Recovered_0090\":\"300.0\",\"Recovered_0150\":\"400\"");

        s.Curve.Points.Select(p => p.PctRecovered).Should().Equal(10, 90);
        s.Warnings.Should().HaveCount(2);
        s.Extra["Recovered_0050"].Should().Be("sin dato");
    }
}

public class PrintedReportFieldsTests
{
    [Fact]
    public void EmptyOperator_DoesNotCaptureTheNextLine()
    {
        var report = "Operator :\r\nSample ID : LXV10\r\nProduct : Gasoil\r\n";

        PrintRegex.Operator().Match(report).Success.Should().BeFalse("antes el operador quedaba como 'Sample ID : LXV10'");
        PrintRegex.SampleId().Match(report).Groups[1].Value.Should().Be("LXV10");
        PrintRegex.Product().Match(report).Groups[1].Value.Should().Be("Gasoil");
    }

    [Fact]
    public void EmptySampleId_DoesNotCaptureTheProductLine()
    {
        var report = "Operator : ANA\nSample ID :\nProduct : Gasoil\n";

        PrintRegex.SampleId().Match(report).Success.Should().BeFalse();
        PrintRegex.Operator().Match(report).Groups[1].Value.Should().Be("ANA");
    }

    [Fact]
    public void OperatorWithSeveralWords_IsKeptWhole()
        => PrintRegex.Operator().Match("Operator :  ANA MARIA  \r\n").Groups[1].Value.Should().Be("ANA MARIA");

    [Theory]
    [InlineData("-5.7 C", "-5.7")]
    [InlineData("-5,7 C", "-5,7")]
    [InlineData("210,5 C", "210,5")]
    public void NumbersWithComma_AreTakenWhole(string text, string expected)
        => PrintRegex.NumericCelsius().Match(text).Groups[1].Value.Should().Be(expected);

    [Fact]
    public void DistillationRowWithComma_IsNotCutAtTheComma()
    {
        var m = PrintRegex.DistillationRow().Match("  50 %    210,5   ");

        m.Groups[2].Value.Should().Be("210,5", "antes se tomaba solo 210");
    }
}

public class PrintJobEndDetectionTests
{
    private static readonly byte[] Uel = { 0x1B, (byte)'%', (byte)'-', (byte)'1', (byte)'2', (byte)'3', (byte)'4', (byte)'5', (byte)'X' };

    // simula como llega un trabajo de impresion por tramos y cuenta las marcas igual que el servidor
    private static int CountAsItArrives(params byte[][] chunks)
    {
        var buffer = new List<byte>();
        var count = 0;
        foreach (var chunk in chunks)
        {
            var before = buffer.Count;
            buffer.AddRange(chunk);
            count += before == 0 ? PrintServer.CountSubseq(buffer, Uel) : PrintServer.CountNewMarkers(buffer, before, Uel);
        }
        return count;
    }

    [Fact]
    public void StartMarkerAloneInTheFirstPacket_IsCountedOnce()
    {
        // el caso que cortaba el informe: la marca inicial llega sola y despues el contenido
        var count = CountAsItArrives(Uel, Encoding.ASCII.GetBytes("contenido del informe"));

        count.Should().Be(1, "antes se contaba dos veces y el informe se daba por terminado con un solo tramo");
    }

    [Fact]
    public void MarkerSplitBetweenTwoPackets_IsCountedOnce()
    {
        var first = Encoding.ASCII.GetBytes("datos").Concat(Uel.Take(4)).ToArray();
        var second = Uel.Skip(4).Concat(Encoding.ASCII.GetBytes("mas")).ToArray();

        CountAsItArrives(first, second).Should().Be(1);
    }

    [Fact]
    public void StartAndEndMarkers_InAnySplit_AreTwo()
    {
        var job = Uel.Concat(Encoding.ASCII.GetBytes("informe completo")).Concat(Uel).ToArray();

        for (var cut = 1; cut < job.Length; cut++)
            CountAsItArrives(job[..cut], job[cut..]).Should().Be(2, $"cortando en el byte {cut}");
    }
}

public class PrintConfirmationTests
{
    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    // manda un trabajo de impresion IPP y devuelve el codigo de estado de la respuesta
    private static async Task<int> SendIppJobAsync(IRawMessageStore raw)
    {
        var processing = new SampleProcessingService(
            Substitute.For<IPluginRegistry>(), Substitute.For<ISampleRepository>(), Substitute.For<IInstrumentRepository>(),
            raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        var port = FreeTcpPort();
        var server = new PrintServer(new IPEndPoint(IPAddress.Loopback, port), new ReceivePrintUseCase(processing));
        using var cts = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var run = server.RunAsync(listener, cts.Token);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            var stream = client.GetStream();
            var body = new byte[] { 0x01, 0x01, 0x00, 0x02, 0, 0, 0, 7 }.Concat(Encoding.ASCII.GetBytes("informe de prueba")).ToArray();
            var head = Encoding.ASCII.GetBytes($"POST /ipp HTTP/1.1\r\nContent-Type: application/ipp\r\nContent-Length: {body.Length}\r\n\r\n");
            await stream.WriteAsync(head.Concat(body).ToArray());

            var response = new List<byte>();
            var buffer = new byte[2048];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            int n;
            while ((n = await stream.ReadAsync(buffer, timeout.Token)) > 0) response.AddRange(buffer[..n]);

            var all = response.ToArray();
            var bodyStart = PrintServer.IndexOfSubseq(response, "\r\n\r\n"u8.ToArray()) + 4;
            all.Skip(bodyStart + 4).Take(4).Should().Equal(new byte[] { 0, 0, 0, 7 }, "la respuesta repite el numero de pedido");
            return (all[bodyStart + 2] << 8) | all[bodyStart + 3];
        }
        finally
        {
            cts.Cancel();
            try { await run; } catch { /* se esta deteniendo */ }
        }
    }

    [Fact]
    public async Task WhenTheReportIsStored_TheDeviceGetsOk()
    {
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);

        (await SendIppJobAsync(raw)).Should().Be(0x0000);
        await raw.ReceivedWithAnyArgs(1).StoreAsync(default, default, default!, default, default, default);
    }

    [Fact]
    public async Task WhenTheReportCannotBeStored_TheDeviceGetsAnError_SoItSendsItAgain()
    {
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ThrowsAsyncForAnyArgs(new IOException("disco lleno"));

        (await SendIppJobAsync(raw)).Should().Be(0x0500, "antes se respondía 'recibido' antes de intentar guardar");
    }
}

public class UnreadableConfigTests
{
    [Fact]
    public void WhenTheFileCannotBeRead_ItDoesNotStartWithFactoryValues()
    {
        using var td = new TempDir();
        var path = td.File("settings.json");
        File.WriteAllText(path, "{ \"version\": 1, \"general\": { \"delimiter\": \"|\" } }");

        // otro programa tiene el archivo tomado
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var act = () => ConfigStore.Load(path, readAttempts: 3, retryDelayMs: 10);

            act.Should().Throw<ConfigUnreadableException>("antes arrancaba en silencio con valores de fábrica");
        }

        // el archivo sigue intacto y, ya libre, se lee bien
        var store = ConfigStore.Load(path);
        store.Snapshot().General.Delimiter.Should().Be("|");
        store.LoadProblem.Should().BeNull();
    }

    [Fact]
    public void WhenTheFileIsReleasedInTime_ItIsReadOnARetry()
    {
        using var td = new TempDir();
        var path = td.File("settings.json");
        File.WriteAllText(path, "{ \"version\": 1, \"general\": { \"delimiter\": \"|\" } }");

        var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Run(async () => { await Task.Delay(150); locked.Dispose(); });

        var store = ConfigStore.Load(path, readAttempts: 40, retryDelayMs: 25);
        release.Wait();

        store.Snapshot().General.Delimiter.Should().Be("|");
    }

    [Fact]
    public void WhenTheContentIsDamaged_ItStartsWithDefaults_KeepsACopy_AndSaysSo()
    {
        using var td = new TempDir();
        var path = td.File("settings.json");
        File.WriteAllText(path, "{ esto no es json");

        var store = ConfigStore.Load(path);

        store.Snapshot().General.Delimiter.Should().Be(";");
        store.LoadProblem.Should().NotBeNull().And.Contain("dañada");
        Directory.GetFiles(td.Path, "settings.json.broken-*").Should().ContainSingle("el archivo dañado no se pierde");
    }
}
