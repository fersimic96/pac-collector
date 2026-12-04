using System.Collections.Concurrent;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Persistence;

public sealed class InMemorySampleRepository : ISampleRepository
{
    private readonly ConcurrentDictionary<string, Sample> _byUuid = new(StringComparer.Ordinal);

    public Task SaveReceivedSampleAsync(Sample sample, CancellationToken ct = default)
    {
        _byUuid[sample.Uuid] = sample;
        _folder[sample.Uuid] = (SampleFolderState.Waiting, null);   // todavia no se intento bajar a su carpeta
        return Task.CompletedTask;
    }

    public Task<Sample?> FindByUuidAsync(string uuid, CancellationToken ct = default)
    {
        _byUuid.TryGetValue(uuid, out var s);
        return Task.FromResult<Sample?>(s);
    }

    public Task<bool> ExistsForRunAsync(
        string serial,
        string sampleIdentifier,
        DateTimeOffset startAt,
        CancellationToken ct = default)
    {
        var exists = _byUuid.Values.Any(s =>
            s.Serial.AsString == serial
            && s.SampleIdentifier == sampleIdentifier
            && s.StartAt == startAt);
        return Task.FromResult(exists);
    }

    public Task<Sample?> FindForRunAsync(
        string serial,
        string sampleIdentifier,
        DateTimeOffset startAt,
        string? exceptUuid = null,
        CancellationToken ct = default)
    {
        var found = _byUuid.Values
            .Where(s => s.Serial.AsString == serial
                        && s.SampleIdentifier == sampleIdentifier
                        && s.StartAt == startAt
                        && s.Uuid != exceptUuid)
            .OrderBy(s => s.ReceivedAt)
            .FirstOrDefault();
        return Task.FromResult<Sample?>(found);
    }

    public Task ReplaceAsync(Sample sample, CancellationToken ct = default)
    {
        if (!_byUuid.ContainsKey(sample.Uuid))
            throw new InvalidOperationException($"no hay una muestra guardada con la uuid {sample.Uuid}");
        _byUuid[sample.Uuid] = sample;
        return Task.CompletedTask;
    }

    public Task<bool> ExistsWithContentAsync(string serial, string contentHash, CancellationToken ct = default)
        => Task.FromResult(_byUuid.Values.Any(s => s.Serial.AsString == serial && s.ContentHash == contentHash));

    private readonly ConcurrentDictionary<string, bool> _exported = new(StringComparer.Ordinal);

    // en que quedo el archivo de la carpeta destino de cada muestra
    private readonly ConcurrentDictionary<string, (SampleFolderState State, string? Error)> _folder = new(StringComparer.Ordinal);

    public Task MarkFolderStateAsync(string uuid, SampleFolderState state, string? error = null, CancellationToken ct = default)
    {
        _folder[uuid] = (state, state == SampleFolderState.Failed ? error : null);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> ListAwaitingFolderAsync(string serial, CancellationToken ct = default)
    {
        var list = _byUuid.Values
            .Where(s => s.Serial.AsString == serial && IsAwaitingFolder(s.Uuid))
            .OrderBy(s => s.ReceivedAt).ThenBy(s => s.Uuid, StringComparer.Ordinal)
            .Select(s => s.Uuid)
            .ToList();
        return Task.FromResult<IReadOnlyList<string>>(list);
    }

    public Task<IReadOnlyDictionary<string, int>> CountAwaitingFolderAsync(CancellationToken ct = default)
    {
        var counts = _byUuid.Values
            .Where(s => IsAwaitingFolder(s.Uuid))
            .GroupBy(s => s.Serial.AsString, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return Task.FromResult<IReadOnlyDictionary<string, int>>(counts);
    }

    // para los tests: en que quedo la carpeta destino de una muestra
    public (SampleFolderState State, string? Error) FolderStateOf(string uuid)
        => _folder.TryGetValue(uuid, out var state) ? state : (SampleFolderState.None, null);

    private bool IsAwaitingFolder(string uuid)
        => _folder.TryGetValue(uuid, out var f) && f.State is SampleFolderState.Waiting or SampleFolderState.Failed;

    public Task MarkExportedAsync(string uuid, CancellationToken ct = default)
    {
        _exported[uuid] = true;
        return Task.CompletedTask;
    }

    public Task MarkExportFailedAsync(string uuid, string reason, CancellationToken ct = default)
    {
        _exported[uuid] = false;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Sample>> ListNotExportedAsync(uint limit, CancellationToken ct = default)
    {
        var list = _byUuid.Values
            .Where(s => !_exported.TryGetValue(s.Uuid, out var done) || !done)
            .OrderBy(s => s.ReceivedAt)
            .Take((int)limit)
            .ToList();
        return Task.FromResult<IReadOnlyList<Sample>>(list);
    }

    public Task<IReadOnlyList<Sample>> ListPaginatedAsync(
        SampleQueryFilters filters,
        uint offset,
        uint limit,
        CancellationToken ct = default)
    {
        Func<Sample, string?> key = filters.SortBy switch
        {
            SampleSort.Serial => s => s.Serial.AsString,
            SampleSort.AnalyzerType => s => s.AnalyzerType,
            SampleSort.SampleIdentifier => s => s.SampleIdentifier,
            SampleSort.Operator => s => s.Operator,
            SampleSort.Program => s => s.Program,
            _ => _ => null,
        };
        var matching = _byUuid.Values.Where(s => Matches(s, filters));
        var sorted = filters.SortBy == SampleSort.ReceivedAt
            ? (filters.Descending ? matching.OrderByDescending(s => s.ReceivedAt) : matching.OrderBy(s => s.ReceivedAt))
            : (filters.Descending
                ? matching.OrderByDescending(key, StringComparer.OrdinalIgnoreCase)
                : matching.OrderBy(key, StringComparer.OrdinalIgnoreCase)).ThenByDescending(s => s.ReceivedAt);
        var ordered = sorted
            .Skip((int)offset)
            .Take((int)limit)
            .ToList();
        return Task.FromResult<IReadOnlyList<Sample>>(ordered);
    }

    public Task<ulong> CountAsync(SampleQueryFilters filters, CancellationToken ct = default)
    {
        var count = (ulong)_byUuid.Values.Count(s => Matches(s, filters));
        return Task.FromResult(count);
    }

    public Task<ulong> CountReceivedSinceAsync(DateTimeOffset since, CancellationToken ct = default)
    {
        var count = (ulong)_byUuid.Values.Count(s => s.ReceivedAt >= since);
        return Task.FromResult(count);
    }

    private static bool Matches(Sample s, SampleQueryFilters f)
    {
        if (!Contains(s.Serial.AsString, f.Serial)) return false;
        if (!Contains(s.Program, f.Program)) return false;
        if (!Contains(s.Operator, f.Operator)) return false;
        if (!string.IsNullOrEmpty(f.AnalyzerType) && s.AnalyzerType != f.AnalyzerType) return false;
        if (f.From is { } from && s.ReceivedAt < from) return false;
        if (f.To is { } to && s.ReceivedAt > to) return false;
        return true;
    }

    // "contiene", sin distinguir mayusculas; sin texto buscado, todo coincide
    private static bool Contains(string? value, string? wanted)
        => string.IsNullOrWhiteSpace(wanted)
           || (value is not null && value.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase));
}
