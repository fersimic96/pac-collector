using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Network.Poll;

/// <summary>
/// Estado en vivo que devuelve <c>Get PollStatus</c>. Los valores numéricos se
/// guardan crudos (como vienen del equipo) y se exponen propiedades escaladas
/// para comodidad. Regla clave: <see cref="HasNewResult"/> es el bit 0 de
/// <c>ulNewData</c>; solo cuando está en true se debe pedir <c>Get Result</c>.
/// </summary>
public sealed record OptiDistStatus(
    string SerialNumber,
    string InstrumentName,
    string ProtocolVersion,
    int DistillationStatus,
    string DistillationStatusText,
    double ActVolumeRaw,
    double ChargeVolumeRaw,
    double DistRateRaw,
    ulong TestRunCriteria,
    int BasePlateId,
    string BasePlate,
    double VaporTmpCRaw,
    double SampleTmpCRaw,
    double HeaterTmpCRaw,
    double CondenserTmpCRaw,
    double ReceiverTmpCRaw,
    double AmbientTmpCRaw,
    double AirPressureRaw,
    string SampleNo,
    string Notes,
    string Operator,
    string ProductName,
    int TemperatureUnit,
    int PressureUnit,
    int DistTimeSeconds,
    ulong NewData,
    int AlarmId,
    int MsgId,
    ulong AnalyserModified)
{
    public bool HasNewResult => (NewData & 1UL) != 0;

    public double? ActVolume => Scale(ActVolumeRaw, OptiDistProtocol.Hundredths);
    public double? ChargeVolume => Scale(ChargeVolumeRaw, OptiDistProtocol.Hundredths);
    public double? DistRate => Scale(DistRateRaw, OptiDistProtocol.Thousandths);
    public double? VaporTmpC => Scale(VaporTmpCRaw, OptiDistProtocol.Thousandths);
    public double? SampleTmpC => Scale(SampleTmpCRaw, OptiDistProtocol.Thousandths);
    public double? HeaterTmpC => Scale(HeaterTmpCRaw, OptiDistProtocol.Thousandths);
    public double? CondenserTmpC => Scale(CondenserTmpCRaw, OptiDistProtocol.Thousandths);
    public double? ReceiverTmpC => Scale(ReceiverTmpCRaw, OptiDistProtocol.Thousandths);
    public double? AmbientTmpC => Scale(AmbientTmpCRaw, OptiDistProtocol.Thousandths);

    public string TemperatureUnitText => TemperatureUnit == 1 ? "F" : "C";

    public string PressureUnitText => PressureUnit switch
    {
        0 => "Pa",
        1 => "hPa",
        2 => "kPa",
        3 => "mbar",
        4 => "Bar",
        5 => "mmHg",
        6 => "psi",
        7 => "Torr",
        _ => "?",
    };

    private static double? Scale(double raw, int divisor)
        => OptiDistProtocol.IsSentinel(raw) ? null : OptiDistProtocol.Scale(raw, divisor);
}

/// <summary>
/// Resultado completo que devuelve <c>Get Result</c>. Contiene los campos que
/// necesita el pipeline de PAC Collector, la curva de destilación y un
/// diccionario con todos los escalares crudos para auditoría/exportación.
/// </summary>
public sealed record OptiDistResult(
    string RawXml,
    string SerialNumber,
    string InstrumentName,
    string SampleNo,
    string Operator,
    string Notes,
    DateTimeOffset? StartAt,
    DateTimeOffset? EndAt,
    double EndType,
    double? Recovery,
    double? Residue,
    double? Loss,
    double? FbpVapTemp,
    double? FbpVolume,
    double? IbpObserved,
    int TestDurationSeconds,
    string StandardName,
    string ProfileName,
    string ReportName,
    IReadOnlyList<CurvePoint> Curve,
    IReadOnlyDictionary<string, string> Extra)
{
    /// <summary>
    /// IRIS marca como 'B' los resultados con EndType 5, 6 o 7 (abortados o
    /// incompletos) y como 'C' el resto. Para PAC Collector, EndOfTest queda
    /// false en esos tres casos.
    /// </summary>
    public bool EndOfTest => EndType is not (5.0 or 6.0 or 7.0);

    public Sample ToSample(string? sourceIp, DateTimeOffset receivedAt)
    {
        var serial = AnalyzerSerial.Create(SerialNumber);
        var curve = BuildCurve();
        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in Extra)
            extra[key] = value;

        return new Sample
        {
            Uuid = Guid.NewGuid().ToString(),
            Serial = serial,
            AnalyzerType = OptiDistProtocol.AnalyzerType,
            SampleIdentifier = SampleNo.Trim(),
            Operator = string.IsNullOrWhiteSpace(Operator) ? null : Operator.Trim(),
            Program = !string.IsNullOrWhiteSpace(StandardName) ? StandardName.Trim() : ProfileName.Trim(),
            StartAt = StartAt,
            EndAt = EndAt,
            Ibp = IbpObserved,
            Fbp = FbpVapTemp,
            Residue = Residue,
            Recovery = Recovery,
            FbpVolume = FbpVolume,
            EndOfTest = EndOfTest,
            AlarmBitmask = null,
            Curve = curve,
            Extra = extra,
            SourceIp = sourceIp,
            ReceivedAt = receivedAt,
            RawJson = RawXml,
            RawFormat = "xml",
            IsDistillation = true,
        };
    }

    private DistillationCurve BuildCurve()
    {
        if (Curve.Count == 0)
            return DistillationCurve.Empty();

        // un punto fuera de rango no descarta los demas
        return DistillationCurve.CreateSkippingInvalid(Curve, out _);
    }
}
