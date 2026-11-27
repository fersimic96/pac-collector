using FluentAssertions;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Persistence.Sqlite;

namespace PacCollector.Infrastructure.Tests.Persistence;

// busqueda de muestras: "contiene" y orden por columna. Los mismos casos corren
// contra la base SQLite y contra el repositorio en memoria.
public class SampleSearchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 13, 0, 0, TimeSpan.Zero);

    private static Sample Make(string uuid, string serial, string? op, string type, int minutes) => new()
    {
        Uuid = uuid,
        Serial = AnalyzerSerial.Create(serial),
        AnalyzerType = type,
        SampleIdentifier = "M-" + uuid,
        Operator = op,
        Program = "D86",
        Curve = DistillationCurve.Empty(),
        ReceivedAt = T0.AddMinutes(minutes),
        ContentHash = uuid,
    };

    private static async Task<ISampleRepository> Filled(ISampleRepository repo)
    {
        await repo.SaveReceivedSampleAsync(Make("a", "2125", "Lucas", "OptiPMD", 1));
        await repo.SaveReceivedSampleAsync(Make("b", "1216", "ANA", "OptiPMD", 2));
        await repo.SaveReceivedSampleAsync(Make("c", "8035", "lucia", "OptiCPP", 3));
        await repo.SaveReceivedSampleAsync(Make("d", "8076", null, "OptiFZP", 4));
        await repo.SaveReceivedSampleAsync(Make("e", "50_1", "100%", "OptiCPP", 5));
        return repo;
    }

    private static async Task RunOnBoth(Func<ISampleRepository, Task> check)
    {
        await check(await Filled(new InMemorySampleRepository()));

        using var td = new TempDir();
        await check(await Filled(new SqliteSampleRepository(SqliteDatabase.Open(td.File("pac.db")))));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    private static async Task<string> Uuids(ISampleRepository repo, SampleQueryFilters f)
        => string.Join(",", (await repo.ListPaginatedAsync(f, 0, 50)).Select(s => s.Uuid));

    [Fact]
    public Task PartOfTheSerial_FindsTheInstrument() => RunOnBoth(async repo =>
    {
        (await Uuids(repo, new SampleQueryFilters(Serial: "21"))).Should().Be("b,a", "antes '21' no encontraba nada hasta escribir '2125' completo");
        (await repo.CountAsync(new SampleQueryFilters(Serial: "21"))).Should().Be(2UL);
    });

    [Fact]
    public Task Operator_IsFoundWithoutMatchingCase() => RunOnBoth(async repo =>
        (await Uuids(repo, new SampleQueryFilters(Operator: "LUC"))).Should().Be("c,a"));

    [Fact]
    public Task SpacesAroundTheText_AreIgnored_AndEmptyTextDoesNotFilter() => RunOnBoth(async repo =>
    {
        (await Uuids(repo, new SampleQueryFilters(Operator: " ana "))).Should().Be("b");
        (await repo.CountAsync(new SampleQueryFilters(Serial: "  "))).Should().Be(5UL);
    });

    [Fact]
    public Task PercentAndUnderscore_AreSearchedAsText() => RunOnBoth(async repo =>
    {
        (await Uuids(repo, new SampleQueryFilters(Operator: "%"))).Should().Be("e");
        (await Uuids(repo, new SampleQueryFilters(Serial: "_"))).Should().Be("e");
    });

    [Fact]
    public Task AnalyzerType_IsExact() => RunOnBoth(async repo =>
        (await Uuids(repo, new SampleQueryFilters(AnalyzerType: "OptiCPP"))).Should().Be("e,c"));

    [Fact]
    public Task SortBySerial_BothDirections() => RunOnBoth(async repo =>
    {
        (await Uuids(repo, new SampleQueryFilters(SortBy: SampleSort.Serial, Descending: false))).Should().Be("b,a,e,c,d");
        (await Uuids(repo, new SampleQueryFilters(SortBy: SampleSort.Serial, Descending: true))).Should().Be("d,c,e,a,b");
    });

    [Fact]
    public Task SortByReceivedAscending_OldestFirst() => RunOnBoth(async repo =>
        (await Uuids(repo, new SampleQueryFilters(SortBy: SampleSort.ReceivedAt, Descending: false))).Should().Be("a,b,c,d,e"));

    [Fact]
    public Task SortByOperator_IgnoresCase() => RunOnBoth(async repo =>
        (await Uuids(repo, new SampleQueryFilters(Serial: "2", SortBy: SampleSort.Operator, Descending: false))).Should().Be("b,a"));

    [Theory]
    [InlineData("serial", SampleSort.Serial)]
    [InlineData("OPERATOR", SampleSort.Operator)]
    [InlineData("sample", SampleSort.SampleIdentifier)]
    [InlineData("type", SampleSort.AnalyzerType)]
    [InlineData("program", SampleSort.Program)]
    [InlineData("received", SampleSort.ReceivedAt)]
    [InlineData(null, SampleSort.ReceivedAt)]
    [InlineData("payload; DROP TABLE samples", SampleSort.ReceivedAt)]
    public void SortName_IsTakenFromAFixedList(string? name, SampleSort expected)
        => ListSamplesUseCase.ParseSort(name).Should().Be(expected);
}
