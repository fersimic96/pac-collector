using PacCollector.Application.Dtos;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

public sealed class ListSamplesUseCase
{
    private readonly ISampleRepository _samples;

    public ListSamplesUseCase(ISampleRepository samples) => _samples = samples;

    // un nombre que no se conoce ordena por fecha de llegada: nunca llega texto libre a la base
    public static SampleSort ParseSort(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "serial" => SampleSort.Serial,
        "type" => SampleSort.AnalyzerType,
        "sample" => SampleSort.SampleIdentifier,
        "operator" => SampleSort.Operator,
        "program" => SampleSort.Program,
        _ => SampleSort.ReceivedAt,
    };

    // solo los tres valores conocidos; cualquier otro texto no filtra
    public static string? ParseCorrectionStatus(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "held" => "held",
        "corrected" => "corrected",
        "excluded" => "excluded",
        _ => null,
    };

    public async Task<SamplePage> ExecuteAsync(
        SampleFiltersInput filters,
        uint offset,
        uint limit,
        CancellationToken ct = default)
    {
        var domainFilters = new SampleQueryFilters(
            Serial: filters.Serial,
            Program: filters.Program,
            Operator: filters.Operator,
            From: filters.From,
            To: filters.To,
            AnalyzerType: filters.AnalyzerType,
            SortBy: ParseSort(filters.SortBy),
            Descending: filters.Descending,
            CorrectionStatus: ParseCorrectionStatus(filters.CorrectionStatus));

        var entities = await _samples.ListPaginatedAsync(domainFilters, offset, limit, ct);
        var total = await _samples.CountAsync(domainFilters, ct);
        return new SamplePage(
            Items: entities.Select(SampleOutputDto.FromEntity).ToList(),
            Total: total,
            Offset: offset,
            Limit: limit);
    }
}
