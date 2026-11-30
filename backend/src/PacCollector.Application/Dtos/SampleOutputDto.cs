using PacCollector.Domain.Entities;

namespace PacCollector.Application.Dtos;

public sealed record CurvePointDto(double PctRecovered, double TemperatureC);

public sealed record SampleOutputDto(
    string Uuid,
    string Serial,
    string AnalyzerType,
    string SampleIdentifier,
    string? Operator,
    string? Program,
    DateTimeOffset? StartAt,
    DateTimeOffset? EndAt,
    double? Ibp,
    double? Fbp,
    double? Residue,
    double? Recovery,
    double? FbpVolume,
    bool? EndOfTest,
    ulong? AlarmBitmask,
    IReadOnlyList<CurvePointDto> Curve,
    IReadOnlyDictionary<string, string> Extra,
    string? SourceIp,
    DateTimeOffset ReceivedAt,
    // cosas del mensaje que no se pudieron leer bien
    IReadOnlyList<string> Warnings,
    // unidad que informo el equipo, por clave de resultado
    IReadOnlyDictionary<string, string> Units,
    // Lo que hicieron las reglas de correccion, o null si este tipo de equipo no tiene.
    // Los valores de Extra son SIEMPRE los que mando el equipo; los corregidos estan aca.
    SampleCorrectionDto? Correction = null)
{
    public static SampleOutputDto FromEntity(Sample s) => new(
        Uuid: s.Uuid,
        Serial: s.Serial.AsString,
        AnalyzerType: s.AnalyzerType,
        SampleIdentifier: s.SampleIdentifier,
        Operator: s.Operator,
        Program: s.Program,
        StartAt: s.StartAt,
        EndAt: s.EndAt,
        Ibp: s.Ibp,
        Fbp: s.Fbp,
        Residue: s.Residue,
        Recovery: s.Recovery,
        FbpVolume: s.FbpVolume,
        EndOfTest: s.EndOfTest,
        AlarmBitmask: s.AlarmBitmask,
        Curve: s.Curve.Points.Select(p => new CurvePointDto(p.PctRecovered, p.TemperatureC)).ToList(),
        Extra: new Dictionary<string, string>(s.Extra),
        SourceIp: s.SourceIp,
        ReceivedAt: s.ReceivedAt,
        Warnings: s.Warnings.ToList(),
        Units: new Dictionary<string, string>(s.Units),
        Correction: SampleCorrectionDto.FromDomain(s.Correction));
}
