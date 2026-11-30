namespace PacCollector.Application.Dtos;

public sealed record SampleFiltersInput(
    string? Serial = null,
    string? Program = null,
    string? Operator = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? AnalyzerType = null,
    // received | serial | type | sample | operator | program. Otro valor = por fecha de llegada.
    string? SortBy = null,
    bool Descending = true,
    // held (retenidas) | corrected | excluded. Otro valor = todas
    string? CorrectionStatus = null);
