using PacCollector.Application.Dtos;
using PacCollector.Application.Services;
using PacCollector.Domain.Corrections;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// LEER las reglas de correccion: las vigentes de todos los tipos de equipo, las de
// uno, o todas las versiones que tuvo.
public sealed class GetCorrectionRulesUseCase
{
    private readonly ICorrectionRuleStore _rules;

    public GetCorrectionRulesUseCase(ICorrectionRuleStore rules) => _rules = rules;

    public IReadOnlyList<CorrectionRuleSetDto> List()
        => _rules.ListCurrent().Select(CorrectionRuleSetDto.FromDomain).ToList();

    public CorrectionRuleSetDto? Get(string analyzerType)
        => _rules.Current(analyzerType) is { } rules ? CorrectionRuleSetDto.FromDomain(rules) : null;

    public async Task<IReadOnlyList<CorrectionRuleSetDto>> HistoryAsync(string analyzerType, CancellationToken ct = default)
        => (await _rules.HistoryAsync(analyzerType, ct)).Select(CorrectionRuleSetDto.FromDomain).ToList();
}

// Revisa unas reglas antes de guardarlas. Lo comparten "guardar" y "vista previa",
// para que digan lo mismo.
public sealed class CorrectionRuleChecker
{
    private readonly IPluginRegistry _plugins;

    public CorrectionRuleChecker(IPluginRegistry plugins) => _plugins = plugins;

    public IReadOnlyList<string> Check(CorrectionRuleSet rules)
    {
        var problems = rules.Validate().ToList();

        var type = _plugins.DescribeTypes()
            .FirstOrDefault(t => string.Equals(t.AnalyzerType, rules.AnalyzerType, StringComparison.OrdinalIgnoreCase));
        if (type is null)
        {
            problems.Add($"no hay ningún plugin activo para el tipo de equipo \"{rules.AnalyzerType}\"");
            return problems;
        }

        // Una regla con el analito mal escrito no se aplicaria nunca, y ese valor saldria
        // sin corregir sin que nadie lo note. Por eso se compara contra los resultados
        // que el tipo de equipo declara, con la mayuscula y la minuscula exactas.
        if (type.Fields.Count > 0)
            foreach (var analyte in rules.Rules.Select(r => r.Analyte).Where(a => a.Length > 0).Distinct(StringComparer.Ordinal))
                if (!type.Fields.ContainsKey(analyte))
                    problems.Add($"el tipo {type.AnalyzerType} no tiene ningún resultado llamado \"{analyte}\"");

        return problems.Distinct().ToList();
    }
}

// GUARDAR reglas de correccion. Cada guardado es una version nueva; las muestras ya
// corregidas quedan como estaban, con la version con la que se calcularon.
public sealed class SaveCorrectionRulesUseCase
{
    private readonly ICorrectionRuleStore _rules;
    private readonly CorrectionRuleChecker _checker;

    public SaveCorrectionRulesUseCase(ICorrectionRuleStore rules, IPluginRegistry plugins)
    {
        _rules = rules;
        _checker = new CorrectionRuleChecker(plugins);
    }

    public async Task<SaveCorrectionRulesResult> ExecuteAsync(
        string analyzerType, CorrectionRuleSetDto input, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(input.AnalyzerType)
            && !string.Equals(input.AnalyzerType.Trim(), analyzerType, StringComparison.OrdinalIgnoreCase))
            return new SaveCorrectionRulesResult(false,
                [$"las reglas dicen ser de \"{input.AnalyzerType}\" y se están guardando para \"{analyzerType}\""], null);

        var rules = input.ToDomain(analyzerType.Trim());
        var problems = _checker.Check(rules);
        if (problems.Count > 0) return new SaveCorrectionRulesResult(false, problems, null);

        var saved = await _rules.SaveAsync(rules, ct);
        return new SaveCorrectionRulesResult(true, Array.Empty<string>(), CorrectionRuleSetDto.FromDomain(saved));
    }
}

// VISTA PREVIA: que harian unas reglas, todavia sin guardar, con las ultimas muestras
// guardadas de ese tipo de equipo. No guarda ni exporta nada. Sirve para mirar antes
// de activar: cuales quedarian corregidas (y con que valores) y cuales retenidas.
public sealed class PreviewCorrectionUseCase
{
    public const uint MaxSamples = 200;

    private readonly ISampleRepository _samples;
    private readonly CorrectionRuleChecker _checker;

    public PreviewCorrectionUseCase(ISampleRepository samples, IPluginRegistry plugins)
    {
        _samples = samples;
        _checker = new CorrectionRuleChecker(plugins);
    }

    public async Task<CorrectionPreviewDto> ExecuteAsync(
        string analyzerType, CorrectionRuleSetDto input, uint limit = 20, CancellationToken ct = default)
    {
        var rules = input.ToDomain(analyzerType.Trim());
        var problems = _checker.Check(rules);

        var recent = await _samples.ListPaginatedAsync(
            new SampleQueryFilters(AnalyzerType: rules.AnalyzerType), 0, Math.Clamp(limit, 1, MaxSamples), ct);

        var items = recent
            .Select(sample => new CorrectionPreviewItemDto(
                sample.Uuid,
                sample.SampleIdentifier,
                sample.ReceivedAt,
                // el punto que alguien haya asignado a mano a esa muestra se respeta
                SampleCorrectionDto.FromDomain(CorrectionEngine.Evaluate(
                    sample, rules, sample.Correction is { AssignedByHand: true } c ? c.SamplePoint : null))!))
            .ToList();
        return new CorrectionPreviewDto(problems, items);
    }
}

// REVISAR UNA MUESTRA RETENIDA: alguien le asigna el punto de muestreo desde la
// pantalla (o pide probar de nuevo con las reglas de ahora, sin asignar nada). El
// programa recalcula desde los valores originales; si queda corregida, se exporta.
public sealed class ReviewHeldSampleUseCase
{
    private readonly ISampleRepository _samples;
    private readonly ICorrectionRuleStore _rules;
    private readonly SampleProcessingService _processing;

    public ReviewHeldSampleUseCase(ISampleRepository samples, ICorrectionRuleStore rules, SampleProcessingService processing)
    {
        _samples = samples;
        _rules = rules;
        _processing = processing;
    }

    public async Task<ReviewHeldSampleResult> ExecuteAsync(string uuid, string? pointId, CancellationToken ct = default)
    {
        var sample = await _samples.FindByUuidAsync(uuid, ct);
        if (sample is null) return new ReviewHeldSampleResult(false, ["no hay una muestra con ese identificador"], null);

        // Solo las retenidas. Una muestra ya corregida ya se informo: cambiarle el punto
        // mandaria al LIMS un segundo valor para el mismo ensayo.
        if (sample.Correction is not { Status: CorrectionStatus.Held })
            return Rejected("la muestra no está retenida");

        // Sin reglas activas no se puede revisar: liberarla la mandaria sin corregir.
        if (_rules.Current(sample.AnalyzerType) is not { Enabled: true } rules)
            return Rejected($"el tipo {sample.AnalyzerType} no tiene reglas de corrección activas");

        var point = string.IsNullOrWhiteSpace(pointId) ? null : pointId.Trim();
        if (point is not null && !rules.Points.Any(p => string.Equals(p.Id, point, StringComparison.OrdinalIgnoreCase)))
            return Rejected($"el punto de muestreo \"{point}\" no existe en las reglas");

        var reviewed = await _processing.ReviewHeldAsync(sample, point, ct);
        return new ReviewHeldSampleResult(true, Array.Empty<string>(), SampleOutputDto.FromEntity(reviewed));
    }

    private static ReviewHeldSampleResult Rejected(string reason) => new(true, [reason], null);
}
