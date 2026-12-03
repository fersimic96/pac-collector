using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Tests;

// El caso completo, con las piezas reales (plugin, base de datos y archivos) y por
// la misma API que usa la pantalla:
//   1) el equipo manda muestras cuando todavia no tiene carpeta destino: quedan guardadas
//   2) se le configura la carpeta
//   3) las que estaban guardadas bajan solas a esa carpeta
//   4) las que llegan despues van directo
public class WaitingForFolderTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public WaitingForFolderTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.CreateClient();

    private static byte[] OptiPmd(string serial, string sampleId) => Encoding.UTF8.GetBytes(
        "{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"" + serial
        + "\",\"SampleIdentifier\":\"" + sampleId
        + "\",\"OperatorId\":\"PRUEBA\",\"IBP\":\" 142.7\",\"FBP\":\" 366.9\",\"Recovered_0050\":\" 232.5\"}}");

    private Task Receive(string serial, string sampleId)
    {
        _ = Client; // asegura que el host este levantado
        return _fixture.Services.GetRequiredService<ReceiveSampleUseCase>().ExecuteAsync(OptiPmd(serial, sampleId), "192.168.1.20");
    }

    // la carpeta se guarda como lo hace la pantalla, y se espera a que termine lo que corre por detras
    private async Task SetRoute(string serial, object route)
    {
        var resp = await Client.PatchAsJsonAsync($"/api/instruments/{serial}/route", route);
        // contesta enseguida, sin esperar la bajada: 204, o 200 si trae un aviso sobre la carpeta
        resp.IsSuccessStatusCode.Should().BeTrue();
        await Idle();
    }

    private Task Idle() => _fixture.Services.GetRequiredService<FolderDeliveryQueue>().WhenIdleAsync();

    private async Task<int> WaitingOf(string serial)
    {
        var instruments = await Client.GetFromJsonAsync<JsonElement>("/api/instruments");
        return instruments.EnumerateArray().Single(i => i.GetProperty("serial").GetString() == serial)
            .GetProperty("waitingForFolder").GetInt32();
    }

    private string Folder(string name) => Path.Combine(_fixture.DataDir, "salida", name);

    private static string[] FilesIn(string folder)
        => Directory.Exists(folder)
            ? Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).OrderBy(n => n, StringComparer.Ordinal).ToArray()
            : Array.Empty<string>();

    [Fact]
    public async Task SamplesThatArriveBeforeTheFolder_GoDownWhenItIsSet_AndNewOnesGoStraight()
    {
        var folder = Folder("7101");

        // 1) llegan dos muestras; el equipo no tiene carpeta
        await Receive("7101", "A-1");
        await Receive("7101", "A-2");
        (await WaitingOf("7101")).Should().Be(2);
        FilesIn(folder).Should().BeEmpty();

        // 2) y 3) se configura la carpeta: bajan las dos
        await SetRoute("7101", new { hotFolderFormat = "csv_all", hotFolderDir = folder });

        var files = FilesIn(folder);
        files.Should().HaveCount(2);
        files[0].Should().Contain("A-1");
        files[1].Should().Contain("A-2");
        (await File.ReadAllTextAsync(Path.Combine(folder, files[0]))).Should().Contain("AnalyzerSN;7101");
        (await WaitingOf("7101")).Should().Be(0);
        Directory.GetDirectories(folder).Should().BeEmpty("no queda la subcarpeta de temporales");

        // 4) una muestra nueva va directo
        await Receive("7101", "A-3");
        FilesIn(folder).Should().HaveCount(3);
        (await WaitingOf("7101")).Should().Be(0);

        // guardar de nuevo la misma carpeta no manda nada otra vez
        await SetRoute("7101", new { hotFolderFormat = "csv_all", hotFolderDir = folder });
        FilesIn(folder).Should().HaveCount(3);
    }

    [Fact]
    public async Task EachInstrument_OnlyGetsItsOwnSamples()
    {
        await Receive("7102", "B-1");
        await Receive("7103", "C-1");
        await Receive("7103", "C-2");

        // se configura solo el 7102
        await SetRoute("7102", new { hotFolderFormat = "csv_all", hotFolderDir = Folder("7102") });

        FilesIn(Folder("7102")).Should().ContainSingle().Which.Should().Contain("B-1");
        (await WaitingOf("7102")).Should().Be(0);
        (await WaitingOf("7103")).Should().Be(2, "su carpeta todavia no se configuro");

        // y despues el 7103
        await SetRoute("7103", new { hotFolderFormat = "csv_all", hotFolderDir = Folder("7103") });

        FilesIn(Folder("7103")).Should().HaveCount(2);
        FilesIn(Folder("7102")).Should().ContainSingle("las del otro equipo no van a esta carpeta");
    }

    [Fact]
    public async Task ChoosingTheFormatFirst_DoesNothing_UntilTheFolderIsWritten()
    {
        await Receive("7104", "D-1");

        // la pantalla guarda cada campo por separado: primero el formato...
        await SetRoute("7104", new { hotFolderFormat = "csv_all" });
        (await WaitingOf("7104")).Should().Be(1, "con el formato solo todavia no hay a donde bajar");

        // ...y despues la carpeta
        await SetRoute("7104", new { hotFolderDir = Folder("7104") });
        FilesIn(Folder("7104")).Should().ContainSingle();
        (await WaitingOf("7104")).Should().Be(0);
    }

    [Fact]
    public async Task WhenTheFolderCannotBeUsed_TheSamplesKeepWaiting_AndGoDownOnceItIsFixed()
    {
        await Receive("7105", "E-1");
        await Receive("7105", "E-2");
        // la "carpeta" es en realidad un archivo: no se puede escribir adentro
        var broken = Folder("7105");
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        await File.WriteAllTextAsync(broken, "ocupado");

        await SetRoute("7105", new { hotFolderFormat = "csv_all", hotFolderDir = broken });

        (await WaitingOf("7105")).Should().Be(2, "no se pierden: siguen esperando");

        // se arregla y se pide reintentar las exportaciones (lo mismo que pasa al arrancar el programa)
        File.Delete(broken);
        (await Client.PostAsync("/api/samples/retry-exports", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        await Idle();

        FilesIn(broken).Should().HaveCount(2);
        (await WaitingOf("7105")).Should().Be(0);
    }

    [Fact]
    public async Task ChangingTheFolderLater_DoesNotSendAgainWhatWasAlreadyWritten()
    {
        await SetRoute("7106", new { hotFolderFormat = "csv_all", hotFolderDir = Folder("7106-a") });
        await Receive("7106", "F-1");
        FilesIn(Folder("7106-a")).Should().ContainSingle();

        await SetRoute("7106", new { hotFolderDir = Folder("7106-b") });

        FilesIn(Folder("7106-b")).Should().BeEmpty("la que ya bajo a la carpeta anterior no se manda otra vez");
        await Receive("7106", "F-2");
        FilesIn(Folder("7106-b")).Should().ContainSingle().Which.Should().Contain("F-2");
    }
}
