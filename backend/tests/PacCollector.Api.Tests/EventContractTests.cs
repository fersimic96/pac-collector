using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using PacCollector.Api.Endpoints;
using PacCollector.Domain.Ports;

namespace PacCollector.Api.Tests;

// comprueba que el backend manda los avisos en vivo EXACTAMENTE como dice el
// archivo de contrato que tambien lee el frontend
// (frontend/src/domain/events/events.contract.json).
public class EventContractTests
{
    private static readonly DateTimeOffset Ts = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    // los mismos avisos del archivo, en el mismo orden, armados con las clases internas
    private static readonly DomainEvent[] Events =
    {
        new DomainEvent.BeaconReceived("192.168.1.20", Ts),
        new DomainEvent.InstrumentDiscovered("2125", "OptiPMD", "192.168.1.20"),
        new DomainEvent.InstrumentDiscovered("2125", "OptiPMD", null),
        new DomainEvent.SampleReceived("u-1", "2125", "29", 142.7, 366.9),
        new DomainEvent.SampleReceived("u-2", "2125", "30", null, null),
        new DomainEvent.SampleDuplicateSkipped("2125", "29"),
        new DomainEvent.SampleUpdated("u-4", "15003", "D7"),
        new DomainEvent.FolderDeliveryFinished("15003", 3, 0, 0, null),
        new DomainEvent.FolderDeliveryFinished("15003", 1, 1, 2, "write hot folder: sin permiso"),
        new DomainEvent.PluginParseFailed("OptiPMD", "missing AnalyzerSerialNumber"),
        new DomainEvent.UnknownPayloadReceived(null, "192.168.1.20", 120, "invalid JSON", "/data/db/_unknown/x.bin"),
        new DomainEvent.PersistenceFailed("write_artifacts", "2125", "29", "disco lleno"),
        new DomainEvent.PersistenceFailed("touch_instrument", null, null, "base bloqueada"),
    };

    private static string ContractPath()
    {
        const string relative = "frontend/src/domain/events/events.contract.json";
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, relative);
                if (File.Exists(candidate)) return candidate;
            }
        }
        throw new FileNotFoundException(
            "no se encontro el archivo de contrato de avisos; el test no puede darse por bueno sin el", relative);
    }

    [Fact]
    public void BackendEvents_MatchTheContractFileTheFrontendReads()
    {
        var expected = JsonNode.Parse(File.ReadAllText(ContractPath()))!.AsArray();

        expected.Count.Should().Be(Events.Length, "cada ejemplo del contrato tiene su aviso en este test");
        for (var i = 0; i < Events.Length; i++)
        {
            var actual = JsonNode.Parse(WebSocketEndpoints.SerializeEvent(Events[i]))!;
            JsonNode.DeepEquals(actual, expected[i]).Should().BeTrue(
                $"el aviso {i} deberia viajar como {expected[i]!.ToJsonString()} y viaja como {actual.ToJsonString()}");
        }
    }

    [Fact]
    public void UnknownPayload_DoesNotExposeTheDiskPath()
    {
        var unknown = Events.OfType<DomainEvent.UnknownPayloadReceived>().Single();
        var json = JsonSerializer.Deserialize<JsonElement>(WebSocketEndpoints.SerializeEvent(unknown));
        json.GetProperty("data").TryGetProperty("savedPath", out _).Should().BeFalse();
    }

    [Fact]
    public void EveryDomainEventType_HasAnExplicitContract()
    {
        var types = typeof(DomainEvent).GetNestedTypes().Where(t => t.IsSubclassOf(typeof(DomainEvent))).ToList();
        var covered = Events.Select(e => e.GetType()).Distinct().ToList();

        covered.Should().BeEquivalentTo(types, "si se agrega un aviso nuevo hay que sumarlo al contrato");
    }
}
