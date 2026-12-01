using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PacCollector.Application.UseCases;

namespace PacCollector.Api.Tests;

// las reglas de correccion y las muestras retenidas, como las usa la pantalla:
// por la API, con el programa entero levantado. Los factores son inventados.
public class CorrectionEndpointTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public CorrectionEndpointTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.CreateClient();

    // un mensaje con la forma del OptiFuel
    private static byte[] OptiFuel(string sampleId, string ron = "89.0") => Encoding.UTF8.GetBytes(
        "{\"AnalyzerType\":\"OptiFuel\",\"MetadataLst\":{\"InstrumentName\":\"YPF CILC\",\"InstrumentSN\":\"23I-0256\","
        + "\"LimsID\":\"PRUEBA\",\"SampleID\":\"" + sampleId + "\",\"StartTime\":\"2026-11-20T12:11:40\","
        + "\"Operator\":\"GIANI\",\"FuelType\":\"Gasoline\"},\"DataLst\":["
        + "{\"Label\":\"RON\",\"Unit\":\"\",\"Value\":\"" + ron + "\"},"
        + "{\"Label\":\"Density\",\"Unit\":\"kg/m3\",\"Value\":\"654.9\"}]}");

    private Task Receive(byte[] message)
    {
        _ = Client;
        return _fixture.Services.GetRequiredService<ReceiveSampleUseCase>().ExecuteAsync(message, "192.168.1.30");
    }

    private static object Rules(bool enabled = true, string analyte = "RON", decimal slope = 1.01m) => new
    {
        analyzerType = "OptiFuel",
        enabled,
        samplePoint = new
        {
            field = "sampleIdentifier",
            points = new[]
            {
                new { id = "PB11", names = new[] { "PB11" } },
                new { id = "TK112", names = new[] { "TK112", "112" } },
            },
            groups = new Dictionary<string, string[]> { ["TANQUES"] = ["TK112"] },
        },
        rules = new[]
        {
            new { analyte, points = new[] { "PB11" }, slope, intercept = 0m, decimals = 1 },
            new { analyte, points = new[] { "@TANQUES" }, slope = 0.99m, intercept = 0m, decimals = 1 },
        },
        ignoreSampleIds = new[] { "TestSampleID" },
        whenAnalyteHasNoRule = "hold",
    };

    private async Task<JsonElement> Json(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<JsonElement> SearchAsync(object filters)
        => (await Json(await Client.PostAsJsonAsync("/api/samples/search", filters))).GetProperty("items");

    [Fact]
    public async Task TheWholeStory_Rules_HeldSample_AssignThePoint()
    {
        // 1) sin reglas: no hay nada, y la muestra llega sin correccion
        (await Client.GetAsync("/api/corrections/OptiFuel")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Json(await Client.GetAsync("/api/corrections"))).GetArrayLength().Should().Be(0);
        await Receive(OptiFuel("ANTES"));
        var before = (await SearchAsync(new { serial = "23I-0256" }))[0];
        before.GetProperty("correction").ValueKind.Should().Be(JsonValueKind.Null);

        // 2) reglas mal cargadas: no se guardan, y dice por que
        var bad = await Client.PutAsJsonAsync("/api/corrections/OptiFuel", Rules(analyte: "Ron"));
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(bad)).GetProperty("errors")[0].GetString().Should().Contain("\"Ron\"",
            "una regla con el analito mal escrito no se aplicaría nunca y el valor saldría sin corregir");
        (await Client.PutAsJsonAsync("/api/corrections/NoExiste", Rules())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.GetAsync("/api/corrections/OptiFuel")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3) la vista previa muestra que pasaria, sin guardar nada
        var preview = await Json(await Client.PostAsJsonAsync("/api/corrections/OptiFuel/preview", Rules()));
        preview.GetProperty("problems").GetArrayLength().Should().Be(0);
        var previewed = preview.GetProperty("samples")[0];
        previewed.GetProperty("sampleIdentifier").GetString().Should().Be("ANTES");
        previewed.GetProperty("result").GetProperty("status").GetString().Should().Be("held");
        (await Client.GetAsync("/api/corrections/OptiFuel")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 4) se guardan: version 1
        var saved = await Client.PutAsJsonAsync("/api/corrections/OptiFuel", Rules());
        saved.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(saved)).GetProperty("version").GetInt32().Should().Be(1);
        var current = await Json(await Client.GetAsync("/api/corrections/OptiFuel"));
        current.GetProperty("samplePoint").GetProperty("points").GetArrayLength().Should().Be(2);
        current.GetProperty("rules")[0].GetProperty("slope").GetDecimal().Should().Be(1.01m);
        current.GetProperty("whenAnalyteHasNoRule").GetString().Should().Be("hold");

        // 5) una muestra con el punto bien escrito sale corregida; una con error de tipeo queda retenida
        await Receive(OptiFuel("pb-11"));
        await Receive(OptiFuel("PB1l", ron: "90.0"));
        var corrected = (await SearchAsync(new { serial = "23I-0256", correctionStatus = "corrected" }))[0];
        corrected.GetProperty("extra").GetProperty("RON").GetString().Should().Be("89.0", "el valor del equipo no se toca");
        var applied = corrected.GetProperty("correction").GetProperty("applied")[0];
        applied.GetProperty("original").GetString().Should().Be("89.0");
        applied.GetProperty("corrected").GetString().Should().Be("89.9");
        var heldList = await SearchAsync(new { serial = "23I-0256", correctionStatus = "held" });
        heldList.GetArrayLength().Should().Be(1);
        var held = heldList[0];
        held.GetProperty("correction").GetProperty("reason").GetString().Should().Contain("PB1l");
        var uuid = held.GetProperty("uuid").GetString();

        // 6) asignarle un punto que no existe no cambia nada; el correcto la libera
        (await Client.PostAsJsonAsync($"/api/samples/{uuid}/sample-point", new { pointId = "PB99" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.PostAsJsonAsync("/api/samples/no-existe/sample-point", new { pointId = "PB11" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var released = await Client.PostAsJsonAsync($"/api/samples/{uuid}/sample-point", new { pointId = "PB11" });
        released.StatusCode.Should().Be(HttpStatusCode.OK);
        var correction = (await Json(released)).GetProperty("correction");
        correction.GetProperty("status").GetString().Should().Be("corrected");
        correction.GetProperty("assignedByHand").GetBoolean().Should().BeTrue();
        correction.GetProperty("applied")[0].GetProperty("corrected").GetString().Should().Be("90.9", "90,0 × 1,01");
        (await SearchAsync(new { serial = "23I-0256", correctionStatus = "held" })).GetArrayLength().Should().Be(0);
        // ya liberada, no se le puede cambiar el punto: saldria un segundo valor del mismo ensayo
        (await Client.PostAsJsonAsync($"/api/samples/{uuid}/sample-point", new { pointId = "TK112" }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 7) cambiar un factor es una version nueva; la anterior queda en el historial
        (await Json(await Client.PutAsJsonAsync("/api/corrections/OptiFuel", Rules(slope: 1.02m))))
            .GetProperty("version").GetInt32().Should().Be(2);
        var history = await Json(await Client.GetAsync("/api/corrections/OptiFuel/history"));
        history.GetArrayLength().Should().Be(2);
        history[0].GetProperty("version").GetInt32().Should().Be(2);
        history[1].GetProperty("rules")[0].GetProperty("slope").GetDecimal().Should().Be(1.01m);
        (await Json(await Client.GetAsync("/api/corrections"))).GetArrayLength().Should().Be(1);
    }
}
