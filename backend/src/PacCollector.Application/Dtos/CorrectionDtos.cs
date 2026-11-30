using PacCollector.Domain.Corrections;

namespace PacCollector.Application.Dtos;

// Las reglas de correccion tal como viajan entre la pantalla y el programa. Son una
// copia con forma propia: lo de adentro (Domain.Corrections) puede cambiar sin que
// cambie lo que ve la pantalla.
//
// Lo que no viene en un pedido se toma como vacio, no como error: las validaciones
// las hace el dominio, con un mensaje para cada problema.

public sealed record SamplePointDto(string? Id, IReadOnlyList<string>? Names);

public sealed record SamplePointConfigDto(
    // "sampleIdentifier", o la clave de un dato adicional del mensaje
    string? Field,
    IReadOnlyList<SamplePointDto>? Points,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Groups);

// corregido = valor × Slope + Intercept, con Decimals decimales (null = los del valor del equipo)
public sealed record CorrectionRuleDto(
    string? Analyte,
    IReadOnlyList<string>? Points,
    decimal Slope,
    decimal Intercept = 0m,
    int? Decimals = null);

public sealed record CorrectionRuleSetDto(
    string? AnalyzerType,
    bool Enabled,
    SamplePointConfigDto? SamplePoint,
    IReadOnlyList<CorrectionRuleDto>? Rules,
    IReadOnlyList<string>? IgnoreSampleIds,
    // "hold" (retener) o "passThrough" (dejar el valor como llego)
    string? WhenAnalyteHasNoRule,
    // los pone el programa al guardar; en un pedido se ignoran
    int Version = 0,
    DateTimeOffset? SavedAt = null)
{
    public const string Hold = "hold";
    public const string PassThrough = "passThrough";

    public static CorrectionRuleSetDto FromDomain(CorrectionRuleSet r) => new(
        AnalyzerType: r.AnalyzerType,
        Enabled: r.Enabled,
        SamplePoint: new SamplePointConfigDto(
            r.SamplePointField,
            r.Points.Select(p => new SamplePointDto(p.Id, p.Names.ToList())).ToList(),
            r.Groups.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Value.ToList(), StringComparer.Ordinal)),
        Rules: r.Rules.Select(x => new CorrectionRuleDto(x.Analyte, x.Points.ToList(), x.Slope, x.Intercept, x.Decimals)).ToList(),
        IgnoreSampleIds: r.IgnoreSampleIds.ToList(),
        WhenAnalyteHasNoRule: r.WhenAnalyteHasNoRule == MissingRulePolicy.PassThrough ? PassThrough : Hold,
        Version: r.Version,
        SavedAt: r.Version == 0 ? null : r.SavedAt);

    public CorrectionRuleSet ToDomain(string analyzerType) => new()
    {
        AnalyzerType = analyzerType,
        Enabled = Enabled,
        SamplePointField = string.IsNullOrWhiteSpace(SamplePoint?.Field)
            ? CorrectionRuleSet.SampleIdentifierField
            : SamplePoint!.Field!.Trim(),
        Points = (SamplePoint?.Points ?? [])
            .Select(p => new SamplePointDefinition(
                (p.Id ?? string.Empty).Trim(),
                (p.Names ?? []).Select(n => (n ?? string.Empty).Trim()).ToList()))
            .ToList(),
        Groups = (SamplePoint?.Groups ?? new Dictionary<string, IReadOnlyList<string>>())
            .ToDictionary(
                g => g.Key.Trim(),
                g => (IReadOnlyList<string>)(g.Value ?? []).Select(m => (m ?? string.Empty).Trim()).ToList(),
                StringComparer.OrdinalIgnoreCase),
        Rules = (Rules ?? [])
            .Select(r => new CorrectionRule(
                (r.Analyte ?? string.Empty).Trim(),
                (r.Points ?? []).Select(p => (p ?? string.Empty).Trim()).ToList(),
                r.Slope,
                r.Intercept,
                r.Decimals))
            .ToList(),
        IgnoreSampleIds = (IgnoreSampleIds ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList(),
        WhenAnalyteHasNoRule = string.Equals(WhenAnalyteHasNoRule, PassThrough, StringComparison.OrdinalIgnoreCase)
            ? MissingRulePolicy.PassThrough
            : MissingRulePolicy.Hold,
    };
}

// la correccion de un analito de una muestra. Original y Corrected van como texto,
// con sus decimales, para que la pantalla los muestre tal cual.
public sealed record AppliedCorrectionDto(
    string Analyte,
    string Original,
    string Corrected,
    decimal Slope,
    decimal Intercept,
    int Decimals);

public sealed record SampleCorrectionDto(
    // "corrected", "held" (retenida) o "excluded" (no es un ensayo)
    string Status,
    string? SamplePoint,
    string? SamplePointText,
    bool AssignedByHand,
    int RuleSetVersion,
    string? Reason,
    IReadOnlyList<AppliedCorrectionDto> Applied)
{
    public static SampleCorrectionDto? FromDomain(SampleCorrection? c) => c is null ? null : new(
        Status: StatusText(c.Status),
        SamplePoint: c.SamplePoint,
        SamplePointText: c.SamplePointText,
        AssignedByHand: c.AssignedByHand,
        RuleSetVersion: c.RuleSetVersion,
        Reason: c.Reason,
        Applied: c.Applied
            .Select(a => new AppliedCorrectionDto(a.Analyte, a.OriginalText, a.CorrectedText, a.Slope, a.Intercept, a.Decimals))
            .ToList());

    public static string StatusText(CorrectionStatus status) => status switch
    {
        CorrectionStatus.Held => "held",
        CorrectionStatus.Excluded => "excluded",
        _ => "corrected",
    };
}

// que harian unas reglas con una muestra guardada, sin guardar nada
public sealed record CorrectionPreviewItemDto(
    string Uuid,
    string SampleIdentifier,
    DateTimeOffset ReceivedAt,
    SampleCorrectionDto Result);

public sealed record CorrectionPreviewDto(
    // problemas de las reglas; si hay alguno, no se pueden guardar
    IReadOnlyList<string> Problems,
    IReadOnlyList<CorrectionPreviewItemDto> Samples);

// resultado de guardar reglas
public sealed record SaveCorrectionRulesResult(bool Ok, IReadOnlyList<string> Errors, CorrectionRuleSetDto? Saved);

// resultado de revisar una muestra retenida
public sealed record ReviewHeldSampleResult(bool Found, IReadOnlyList<string> Errors, SampleOutputDto? Sample)
{
    public bool Ok => Found && Errors.Count == 0;
}
