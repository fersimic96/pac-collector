using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace PacCollector.Api.Tests;

public class OriginGuardTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public OriginGuardTests(ApiFixture fixture) => _fixture = fixture;

    private async Task<HttpStatusCode> Get(string? origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/config");
        if (origin is not null) request.Headers.Add("Origin", origin);
        return (await _fixture.CreateClient().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task RequestWithoutOrigin_IsAccepted()
        => (await Get(null)).Should().Be(HttpStatusCode.OK);

    [Fact]
    public async Task RequestFromTheSameSite_IsAccepted()
        => (await Get("http://localhost")).Should().Be(HttpStatusCode.OK);

    [Theory]
    [InlineData("http://otro-sitio.example")]
    [InlineData("http://localhost:9999")]
    [InlineData("https://localhost")]
    [InlineData("null")]
    public async Task RequestFromAnotherPage_IsRejected(string origin)
        => (await Get(origin)).Should().Be(HttpStatusCode.Forbidden);

    [Fact]
    public async Task ChangingSomethingFromAnotherPage_IsRejected()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/listeners/stop");
        request.Headers.Add("Origin", "http://otro-sitio.example");

        (await _fixture.CreateClient().SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task NoCorsHeaderIsSent()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Add("Origin", "http://localhost");

        var response = await _fixture.CreateClient().SendAsync(request);

        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }
}

public class InstrumentTypesEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public InstrumentTypesEndpointTests(ApiFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task EveryKnownType_SaysHowItsSamplesAreShown()
    {
        var types = await _fixture.CreateClient().GetFromJsonAsync<JsonElement>("/api/instrument-types");
        var byType = types.EnumerateArray().ToDictionary(t => t.GetProperty("analyzerType").GetString()!);

        byType.Keys.Should().Contain(new[]
        {
            "OptiPMD", "OptiCPP", "OptiFPP", "OptiFZP", "OptiMPP", "OptiMVD", "OptiFuel", "OptiDist",
        });
        byType["OptiPMD"].GetProperty("visualization").GetString().Should().Be("distillation");
        byType["OptiDist"].GetProperty("visualization").GetString().Should().Be("distillation");

        var cloud = byType["OptiCPP"];
        cloud.GetProperty("visualization").GetString().Should().Be("scalar");
        cloud.GetProperty("primaryLabel").GetString().Should().Be("Cloud Point");
        cloud.GetProperty("primaryUnit").GetString().Should().Be("°C");
        var keys = cloud.GetProperty("primaryKeys").EnumerateArray().Select(k => k.GetString()).ToList();
        keys.Should().Contain("CloudpointResult", "el nombre que llega por red")
            .And.Contain("CloudPoint", "el nombre que llega por impresion");

        byType["OptiFuel"].GetProperty("fields").GetProperty("DVPE").GetProperty("unit").GetString().Should().Be("kPa");

        // ningun tipo con un solo valor queda sin decir cual es
        foreach (var t in byType.Values.Where(t => t.GetProperty("visualization").GetString() == "scalar"))
            t.GetProperty("primaryKeys").GetArrayLength().Should().BeGreaterThan(0);
    }
}

public class CatalogAndPollEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public CatalogAndPollEndpointTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.CreateClient();

    [Fact]
    public async Task PollDevice_IsStoredInTheCatalog_WithReadingOffByDefault()
    {
        var create = await Client.PutAsJsonAsync("/api/instruments/D-500",
            new { analyzerType = "OptiDist", connection = "poll", ip = "192.168.1.30" });
        create.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await create.Content.ReadFromJsonAsync<JsonElement>();
        created.GetProperty("connection").GetString().Should().Be("poll");
        created.GetProperty("pollPort").GetInt32().Should().Be(8825);
        created.GetProperty("pollReadResults").GetBoolean().Should().BeFalse();
        created.GetProperty("pollAckResults").GetBoolean().Should().BeFalse("confirmarle resultados al equipo viene apagado");

        var update = await Client.PutAsJsonAsync("/api/instruments/D-500", new { pollReadResults = true, pollIntervalMs = 2000 });
        update.StatusCode.Should().Be(HttpStatusCode.OK);
        (await update.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pollAckResults").GetBoolean().Should().BeFalse(
            "cambiar otro dato no la enciende");

        var ack = await Client.PutAsJsonAsync("/api/instruments/D-500", new { pollAckResults = true });
        ack.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ack.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pollAckResults").GetBoolean().Should().BeTrue();

        var list = await Client.GetFromJsonAsync<JsonElement>("/api/instruments");
        var device = list.EnumerateArray().Single(i => i.GetProperty("serial").GetString() == "D-500");
        device.GetProperty("pollReadResults").GetBoolean().Should().BeTrue();
        device.GetProperty("pollIntervalMs").GetInt32().Should().Be(2000);
        device.GetProperty("lastIp").GetString().Should().Be("192.168.1.30");
    }

    [Fact]
    public async Task ServerStatus_ReportsThePoll()
    {
        var status = await Client.GetFromJsonAsync<JsonElement>("/api/server/status");

        status.GetProperty("pollRunning").GetBoolean().Should().BeFalse("la consulta esta apagada de fabrica");
        status.GetProperty("pollDevices").ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task DisabledPlugin_IsWrittenToTheConfiguration()
    {
        (await Client.PatchAsJsonAsync("/api/plugins/optimvd-builtin/enabled", new { enabled = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var cfg = await Client.GetFromJsonAsync<JsonElement>("/api/config");
        cfg.GetProperty("disabledPlugins").EnumerateArray().Select(p => p.GetString()).Should().Contain("optimvd-builtin");

        (await Client.PatchAsJsonAsync("/api/plugins/optimvd-builtin/enabled", new { enabled = true }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }
}
