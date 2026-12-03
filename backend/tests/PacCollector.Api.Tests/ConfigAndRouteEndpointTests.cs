using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;

namespace PacCollector.Api.Tests;

// pruebas de punta a punta (HTTP -> caso de uso -> settings.json) de los errores
// que tenia la API cuando le hablaba directo a la configuracion
public class ConfigAndRouteEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public ConfigAndRouteEndpointTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.CreateClient();

    // una carpeta escrita para el sistema donde corren los tests (en Linux empieza con "/",
    // en Windows con la letra de la unidad). No hace falta que exista.
    private string AFolder(string name) => Path.Combine(_fixture.DataDir, "salidas", name);

    private async Task<JsonElement> RouteOf(string serial)
    {
        var cfg = await Client.GetFromJsonAsync<JsonElement>("/api/config");
        return cfg.GetProperty("instrumentRoutes").GetProperty(serial);
    }

    [Fact]
    public async Task PatchRoute_WithOnlyAlias_KeepsFormatAndDir()
    {
        var first = await Client.PatchAsJsonAsync("/api/instruments/SN-A/route",
            new { hotFolderFormat = "csv_all", hotFolderDir = AFolder("entrada"), alias = "uno" });
        first.IsSuccessStatusCode.Should().BeTrue();

        var second = await Client.PatchAsJsonAsync("/api/instruments/SN-A/route", new { alias = "dos" });
        second.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var route = await RouteOf("SN-A");
        route.GetProperty("alias").GetString().Should().Be("dos");
        route.GetProperty("hotFolderFormat").GetString().Should().Be("csv_all");
        route.GetProperty("hotFolderDir").GetString().Should().Be(AFolder("entrada"));
    }

    [Fact]
    public async Task PatchRoute_AcceptsShortNamesFormatAndDir()
    {
        var resp = await Client.PatchAsJsonAsync("/api/instruments/SN-B/route",
            new { format = "csv", dir = AFolder("salida") });
        resp.IsSuccessStatusCode.Should().BeTrue();

        var route = await RouteOf("SN-B");
        route.GetProperty("hotFolderFormat").GetString().Should().Be("csv");
        route.GetProperty("hotFolderDir").GetString().Should().Be(AFolder("salida"));
    }

    [Fact]
    public async Task PatchRoute_WithSystemFolder_Returns400AndSavesNothing()
    {
        var resp = await Client.PatchAsJsonAsync("/api/instruments/SN-C/route",
            new { hotFolderDir = "c:\\windows\\System32" });

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var cfg = await Client.GetFromJsonAsync<JsonElement>("/api/config");
        cfg.GetProperty("instrumentRoutes").TryGetProperty("SN-C", out _).Should().BeFalse();
    }

    // ── como esta escrita la carpeta ─────────────────────────────────────────

    [Theory]
    [InlineData("LB_706")]
    [InlineData("export/LB_706")]
    public async Task PatchRoute_WithAFolderThatIsNotAFullPath_Returns400WithTheReason_AndSavesNothing(string folder)
    {
        var resp = await Client.PatchAsJsonAsync("/api/instruments/SN-D/route",
            new { hotFolderFormat = "csv_all", hotFolderDir = folder });

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        errors[0].GetString().Should().Contain(folder).And.Contain("no es una ruta completa");
        var cfg = await Client.GetFromJsonAsync<JsonElement>("/api/config");
        cfg.GetProperty("instrumentRoutes").TryGetProperty("SN-D", out _).Should().BeFalse();
    }

    [Fact]
    public async Task PatchRoute_WithAFolderThatDoesNotExist_SavesIt_AndWarns()
    {
        var folder = AFolder("LB_70-con-error-de-tipeo");

        var resp = await Client.PatchAsJsonAsync("/api/instruments/SN-E/route",
            new { hotFolderFormat = "csv_all", hotFolderDir = folder });

        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var warnings = (await resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("warnings")
            .EnumerateArray().Select(w => w.GetString()!).ToList();
        warnings.Should().Contain(w => w.Contains(folder) && w.Contains("no existía"));
        (await RouteOf("SN-E")).GetProperty("hotFolderDir").GetString().Should().Be(folder, "un aviso no impide guardar");
    }

    [Fact]
    public async Task PatchRoute_WithAFolderThatExists_DoesNotSayItIsMissing()
    {
        var folder = Directory.CreateDirectory(AFolder("ya-existe")).FullName;

        var resp = await Client.PatchAsJsonAsync("/api/instruments/SN-F/route",
            new { hotFolderFormat = "csv_all", hotFolderDir = folder });

        resp.IsSuccessStatusCode.Should().BeTrue();
        // sin avisos la respuesta va sin cuerpo. Si los tests corren dentro de Docker puede
        // venir el aviso de que la carpeta queda adentro del contenedor, pero no el de "no existía".
        if (resp.StatusCode == HttpStatusCode.OK)
            (await resp.Content.ReadAsStringAsync()).Should().NotContain("no existía");
        else
            resp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task PostConfig_WithNullSection_Returns400NotInternalError()
    {
        var body = new StringContent("""{ "version": 1, "general": null }""", Encoding.UTF8, "application/json");

        var resp = await Client.PostAsync("/api/config", body);

        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task PostConfig_RoundTripsWhatGetConfigReturns()
    {
        var current = await Client.GetStringAsync("/api/config");

        var resp = await Client.PostAsync("/api/config", new StringContent(current, Encoding.UTF8, "application/json"));

        resp.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task PatchPluginEnabled_UnknownId_Returns404()
    {
        var resp = await Client.PatchAsJsonAsync("/api/plugins/no-existe/enabled", new { enabled = false });
        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UploadPlugin_ResponseDoesNotExposeDiskPaths()
    {
        var spec = """{ "pluginId": "optix-sin-ruta", "analyzerType": "OptiX", "displayName": "Opti X" }""";
        var resp = await Client.PostAsync("/api/plugins/lims", new StringContent(spec, Encoding.UTF8, "application/json"));

        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var text = await resp.Content.ReadAsStringAsync();
        text.Should().NotContain(_fixture.DataDir.Replace("\\", "\\\\"));
        text.Should().NotContain("savedPath");

        (await Client.DeleteAsync("/api/plugins/lims/optix-sin-ruta")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenNetworkSettings_NoLongerExists()
    {
        var resp = await Client.PostAsync("/api/system/open-network-settings", null);
        resp.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
