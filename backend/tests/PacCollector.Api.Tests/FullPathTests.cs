using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Errors;

namespace PacCollector.Api.Tests;

// el camino completo con las piezas reales: plugin, base de datos y archivos.
// El mensaje entra por el mismo caso de uso que usa el servidor TCP y se
// comprueba lo que despues ve la pantalla por la API.
public class FullPathTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;
    public FullPathTests(ApiFixture fixture) => _fixture = fixture;

    private HttpClient Client => _fixture.CreateClient();

    private static byte[] OptiPmd(string serial, string sampleId) => Encoding.UTF8.GetBytes(
        "{\"AnalyzerType\":\"OptiPMD\",\"DataDictionary\":{\"AnalyzerSerialNumber\":\"" + serial
        + "\",\"SampleIdentifier\":\"" + sampleId
        + "\",\"OperatorId\":\"PRUEBA\",\"IBP\":\" 142.7\",\"FBP\":\" 366.9\",\"Recovered_0050\":\" 232.5\"}}");

    private Task Receive(byte[] message, string ip = "192.168.1.20")
    {
        _ = Client; // asegura que el host este levantado
        return _fixture.Services.GetRequiredService<ReceiveSampleUseCase>().ExecuteAsync(message, ip);
    }

    private async Task<JsonElement> Search(string serial)
        => await (await Client.PostAsJsonAsync("/api/samples/search", new { serial, offset = 0, limit = 50 }))
            .Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task ValidMessage_EndsAsSample_Instrument_RawMessage_AndFiles()
    {
        await Receive(OptiPmd("7001", "M-1"));

        var page = await Search("7001");
        page.GetProperty("total").GetUInt64().Should().Be(1);
        var sample = page.GetProperty("items")[0];
        sample.GetProperty("sampleIdentifier").GetString().Should().Be("M-1");
        sample.GetProperty("ibp").GetDouble().Should().Be(142.7);

        var instruments = await Client.GetFromJsonAsync<JsonElement>("/api/instruments");
        var instrument = instruments.EnumerateArray().Single(i => i.GetProperty("serial").GetString() == "7001");
        instrument.GetProperty("totalSamples").GetUInt64().Should().Be(1);
        instrument.GetProperty("online").GetBoolean().Should().BeTrue();
        instrument.GetProperty("lastIp").GetString().Should().Be("192.168.1.20");

        var messages = await Client.GetFromJsonAsync<JsonElement>("/api/messages?status=processed&limit=500");
        var uuid = sample.GetProperty("uuid").GetString();
        messages.EnumerateArray().Should().Contain(m => m.GetProperty("sampleUuid").GetString() == uuid);

        Directory.EnumerateFiles(Path.Combine(_fixture.DataDir, "db"), "*M-1*", SearchOption.AllDirectories)
            .Should().NotBeEmpty("la exportacion escribe archivos con el identificador de la muestra");
    }

    [Fact]
    public async Task SameMessageTwice_IsStoredOnce_AndBothRawMessagesAreKept()
    {
        var message = OptiPmd("7002", "M-2");

        await Receive(message);
        await Receive(message);

        (await Search("7002")).GetProperty("total").GetUInt64().Should().Be(1);
        var duplicates = await Client.GetFromJsonAsync<JsonElement>("/api/messages?status=duplicate&limit=500");
        duplicates.GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task MessageThePluginCannotRead_IsRejected_ButItsContentCanBeRecovered()
    {
        var broken = Encoding.UTF8.GetBytes("""{"AnalyzerType":"OptiPMD","DataDictionary":{"SampleIdentifier":"sin-serie"}}""");

        var act = () => Receive(broken);
        await act.Should().ThrowAsync<DomainException>();

        var failed = await Client.GetFromJsonAsync<JsonElement>("/api/messages?status=parse_failed&limit=500");
        failed.GetArrayLength().Should().BeGreaterThan(0);
        var id = failed[0].GetProperty("id").GetInt64();
        failed[0].GetProperty("reason").GetString().Should().NotBeNullOrEmpty();

        var content = await Client.GetByteArrayAsync($"/api/messages/{id}/content");
        content.Should().Equal(broken);
    }

    [Fact]
    public async Task DisabledInstrument_ItsMessagesAreKeptButNoSampleIsCreated()
    {
        var create = await Client.PutAsJsonAsync("/api/instruments/7003",
            new { analyzerType = "OptiPMD", alias = "apagado", enabled = false });
        create.StatusCode.Should().Be(HttpStatusCode.Created);

        await Receive(OptiPmd("7003", "M-3"));

        (await Search("7003")).GetProperty("total").GetUInt64().Should().Be(0);
        var kept = await Client.GetFromJsonAsync<JsonElement>("/api/messages?status=instrument_disabled&limit=500");
        kept.GetArrayLength().Should().BeGreaterThan(0);

        // se lo habilita y el siguiente mensaje si entra
        (await Client.PutAsJsonAsync("/api/instruments/7003", new { enabled = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        await Receive(OptiPmd("7003", "M-4"));
        (await Search("7003")).GetProperty("total").GetUInt64().Should().Be(1);

        var instruments = await Client.GetFromJsonAsync<JsonElement>("/api/instruments");
        instruments.EnumerateArray().Single(i => i.GetProperty("serial").GetString() == "7003")
            .GetProperty("alias").GetString().Should().Be("apagado", "recibir una muestra no pisa los datos del catalogo");
    }

    [Fact]
    public async Task Messages_UnknownStatusName_Returns400()
    {
        (await Client.GetAsync("/api/messages?status=inventado")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Client.GetAsync("/api/messages/999999/content")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RetryExports_Returns200WithCounts()
    {
        var resp = await Client.PostAsync("/api/samples/retry-exports", null);
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resp.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("tried", out _).Should().BeTrue();
    }
}
