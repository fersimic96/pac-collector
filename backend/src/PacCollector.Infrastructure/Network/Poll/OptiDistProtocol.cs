using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using PacCollector.Domain.Errors;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Network.Poll;

/// <summary>
/// Protocolo XML del OptiDist por TCP 8825. Solo implementa las dos consultas
/// de lectura comprobadas contra el equipo: <c>Get PollStatus</c> y
/// <c>Get Result</c>. No incluye ningún comando <c>Set</c>.
/// </summary>
public static class OptiDistProtocol
{
    public const string AnalyzerType = "OptiDist";

    /// <summary>Pedido de estado. 143 bytes en UTF-8.</summary>
    public const string PollStatusRequest =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiDist version=\"1\"><Request><command>Get</command><argument>PollStatus</argument></Request></OptiDist>";

    /// <summary>Pedido de resultado. 139 bytes en UTF-8. Solo se envía si el bit 0 de ulNewData está en 1.</summary>
    public const string ResultRequest =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiDist version=\"1\"><Request><command>Get</command><argument>Result</argument></Request></OptiDist>";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Valores que el equipo usa para "sin dato". El vendor los deja pasar sin
    // escalar; acá los convertimos en null para no ensuciar curvas ni campos.
    private static readonly double[] Sentinels =
    [
        -2147483648.0,
        2147483648.0,
        -32768.0,
        32768.0,
    ];

    public static bool IsSentinel(double value) => Sentinels.Any(s => value == s);

    // El equipo manda los valores como enteros: milesimas (97219 = 97,219) o centesimas.
    public const int Thousandths = 1000;
    public const int Hundredths = 100;

    /// <summary>
    /// Pasa un valor entero del equipo a su unidad. Se DIVIDE por 1000 en lugar de
    /// multiplicar por 0,001: 0,001 no se puede escribir exacto en binario y la
    /// multiplicación dejaba decimales de más (97219 daba 97,21900000000001).
    /// La división da el número más cercano al valor real, que se escribe 97,219.
    /// </summary>
    public static double Scale(double raw, int divisor) => raw / divisor;

    public static OptiDistStatus ParseStatus(string xml)
    {
        var doc = ParseXml(xml);
        var status = RequireSection(doc, "PollStatus");

        return new OptiDistStatus(
            SerialNumber: Text(status, "achSerialNumber"),
            InstrumentName: Text(status, "achInstrumentName"),
            ProtocolVersion: Text(status, "achProtocolVersion"),
            DistillationStatus: IntOrZero(status, "nDistillationStatus"),
            DistillationStatusText: Text(status, "achDistillationStatus"),
            ActVolumeRaw: DoubleOrZero(status, "lactVolume"),
            ChargeVolumeRaw: DoubleOrZero(status, "lChargeVolume"),
            DistRateRaw: DoubleOrZero(status, "lDistRate"),
            TestRunCriteria: ULongOrZero(status, "ulTestRunCriteria"),
            BasePlateId: IntOrZero(status, "nBasePlateId"),
            BasePlate: Text(status, "achBasePlate"),
            VaporTmpCRaw: DoubleOrZero(status, "lVaporTmpC"),
            SampleTmpCRaw: DoubleOrZero(status, "lSampleTmpC"),
            HeaterTmpCRaw: DoubleOrZero(status, "lHeaterTmpC"),
            CondenserTmpCRaw: DoubleOrZero(status, "lCondenserTmpC"),
            ReceiverTmpCRaw: DoubleOrZero(status, "lReceiverTmpC"),
            AmbientTmpCRaw: DoubleOrZero(status, "lAmbientTmpC"),
            AirPressureRaw: DoubleOrZero(status, "lAirPressure"),
            SampleNo: Text(status, "achSampleNo"),
            Notes: Text(status, "achNotes"),
            Operator: Text(status, "achOperator"),
            ProductName: Text(status, "achProductName"),
            TemperatureUnit: IntOrZero(status, "nTempUnit"),
            PressureUnit: IntOrZero(status, "nPressureUnit"),
            DistTimeSeconds: IntOrZero(status, "nDistTime"),
            NewData: ULongOrZero(status, "ulNewData"),
            AlarmId: IntOrZero(status, "nAlarmId"),
            MsgId: IntOrZero(status, "nMsgId"),
            AnalyserModified: ULongOrZero(status, "ulAnalyserModi"));
    }

    public static OptiDistResult ParseResult(string xml)
    {
        var doc = ParseXml(xml);
        var result = RequireSection(doc, "Result");
        var common = RequireChild(result, "CommonResultData");
        var dist = RequireChild(result, "DistData");
        var product = OptionalChild(result, "Product");
        var standard = OptionalChild(result, "Standard");
        var report = OptionalChild(result, "Report");

        var serial = Text(common, "chSerialNumber");
        if (string.IsNullOrWhiteSpace(serial))
            throw new MalformedMessageException("OptiDist Result sin chSerialNumber");

        var standardName = Text(standard, "chStdName");
        if (string.IsNullOrWhiteSpace(standardName))
            standardName = Text(product, "chStandard");

        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        FlattenScalars(result, string.Empty, extra);

        return new OptiDistResult(
            RawXml: xml,
            SerialNumber: serial,
            InstrumentName: Text(common, "chInstrumentName"),
            SampleNo: Text(common, "chSampleNo"),
            Operator: Text(common, "chOperator"),
            Notes: Text(common, "chNotes"),
            StartAt: UnixDate(common, "tTimeAtStart"),
            EndAt: UnixDate(common, "tTimeAtEnd"),
            EndType: DoubleOrZero(common, "lEndType"),
            Recovery: ScaledOrNull(common, "lRecovery", Thousandths),
            Residue: ScaledOrNull(common, "lResidu", Thousandths),
            Loss: ScaledOrNull(common, "lLoss", Thousandths),
            FbpVapTemp: ScaledOrNull(common, "lFBPVapTemp", Thousandths),
            FbpVolume: ScaledOrNull(common, "lFBPVolume", Thousandths),
            IbpObserved: ScaledOrNull(dist, "lResultIBPobsv", Thousandths),
            TestDurationSeconds: IntOrZero(common, "nTestDuration"),
            StandardName: standardName,
            ProfileName: Text(product, "chProfileName"),
            ReportName: Text(report, "chReportName"),
            Curve: BuildCurve(dist),
            Extra: extra);
    }

    /// <summary>
    /// La curva principal son 101 puntos de temperatura de vapor observada,
    /// indexados 0..100 % recuperado. Los valores vienen en hexadecimal y
    /// multiplicados por 1000. Los puntos "sin dato" se descartan.
    /// </summary>
    private static IReadOnlyList<CurvePoint> BuildCurve(XElement distData)
    {
        var temperatures = ParseHexArray(distData, "alVapTemp_bin", Thousandths);
        var points = new List<CurvePoint>();
        for (var i = 0; i < temperatures.Count && i <= 100; i++)
        {
            if (temperatures[i] is { } temp && !double.IsNaN(temp))
                points.Add(new CurvePoint(i, temp));
        }
        return points;
    }

    /// <summary>
    /// Convierte una lista de valores hex separados por ';' en doubles,
    /// conservando las posiciones: un valor "sin dato" queda como null.
    /// </summary>
    private static List<double?> ParseHexArray(XElement parent, string name, int divisor)
    {
        var values = new List<double?>();
        var raw = Text(parent, name);
        if (raw.Length == 0)
            return values;

        foreach (var part in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0)
            {
                values.Add(null);
                continue;
            }

            // El vendor usa Convert.ToInt32(x, 16): los 32 bits altos se
            // interpretan como signo. int.TryParse con HexNumber hace lo mismo.
            double numeric;
            if (int.TryParse(part, NumberStyles.HexNumber, Inv, out var i32))
                numeric = i32;
            else if (long.TryParse(part, NumberStyles.HexNumber, Inv, out var i64))
                numeric = i64;
            else
            {
                values.Add(null);
                continue;
            }

            values.Add(IsSentinel(numeric) ? null : Scale(numeric, divisor));
        }

        return values;
    }

    /// <summary>
    /// Las listas de valores del resultado: las etiquetas que terminan en "_bin"
    /// (curvas de temperatura, de calentamiento, de caudal, resultados de las
    /// especificaciones). Cada lista queda con su nombre completo, por ejemplo
    /// "DistData.alVapTempCorrected_bin", y con los valores TAL COMO los manda el
    /// equipo, sin dividir: 34200 son 34,2 grados. Una posicion "sin dato" queda en null.
    ///
    /// No se guardan con la muestra: se leen del mensaje original cuando hacen falta
    /// (hoy, para armar el archivo de LIMS igual al de IRIS).
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<double?>> ReadArrays(string xml)
    {
        var result = RequireSection(ParseXml(xml), "Result");
        var arrays = new SortedDictionary<string, IReadOnlyList<double?>>(StringComparer.Ordinal);
        CollectArrays(result, string.Empty, arrays);
        return arrays;
    }

    private static void CollectArrays(XElement element, string prefix, IDictionary<string, IReadOnlyList<double?>> target)
    {
        foreach (var child in element.Elements())
        {
            var name = child.Name.LocalName;
            if (name.EndsWith("_bin", StringComparison.Ordinal))
                target[$"{prefix}{name}"] = ParseHexArray(element, name, divisor: 1);
            else if (child.HasElements)
                CollectArrays(child, $"{prefix}{name}.", target);
        }
    }

    private static void FlattenScalars(XElement element, string prefix, IDictionary<string, string> target)
    {
        foreach (var child in element.Elements())
        {
            var name = child.Name.LocalName;
            if (name.EndsWith("_bin", StringComparison.Ordinal))
                continue;

            if (child.HasElements)
            {
                FlattenScalars(child, $"{prefix}{name}.", target);
                continue;
            }

            var value = child.Value.Trim();
            if (value.Length > 0)
                target[$"{prefix}{name}"] = value;
        }
    }

    private static XDocument ParseXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            throw new MalformedMessageException("OptiDist XML vacío");

        try
        {
            return XDocument.Parse(xml, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new MalformedMessageException($"OptiDist XML inválido: {ex.Message}");
        }
    }

    private static XElement RequireSection(XDocument doc, string name)
    {
        var root = doc.Root ?? throw new MalformedMessageException("OptiDist XML sin raíz");
        return root.Element(name)
               ?? root.Descendants().FirstOrDefault(e => e.Name.LocalName == name)
               ?? throw new MalformedMessageException($"OptiDist: falta la sección {name}");
    }

    private static XElement RequireChild(XElement parent, string name)
        => parent.Element(name)
           ?? parent.Descendants().FirstOrDefault(e => e.Name.LocalName == name)
           ?? throw new MalformedMessageException($"OptiDist: falta {parent.Name.LocalName}/{name}");

    private static XElement? OptionalChild(XElement parent, string name)
        => parent.Element(name)
           ?? parent.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    private static string Text(XElement? parent, string localName)
    {
        if (parent is null)
            return string.Empty;

        var element = parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
        return element?.Value.Trim() ?? string.Empty;
    }

    private static double DoubleOrZero(XElement parent, string name)
    {
        var text = Text(parent, name);
        return double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, Inv, out var value)
            ? value
            : 0.0;
    }

    private static int IntOrZero(XElement parent, string name)
    {
        var text = Text(parent, name);
        return int.TryParse(text, NumberStyles.Integer, Inv, out var value) ? value : 0;
    }

    private static ulong ULongOrZero(XElement parent, string name)
    {
        var text = Text(parent, name);
        return ulong.TryParse(text, NumberStyles.Integer, Inv, out var value) ? value : 0UL;
    }

    private static double? ScaledOrNull(XElement parent, string name, int divisor)
    {
        var text = Text(parent, name);
        if (text.Length == 0)
            return null;
        if (!double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, Inv, out var value))
            return null;
        return IsSentinel(value) ? null : Scale(value, divisor);
    }

    /// <summary>
    /// La hora de un ensayo. El equipo manda los segundos transcurridos desde el
    /// 1/1/1970 contados en SU reloj, que marca la hora local del laboratorio; no
    /// es hora UTC. IRIS la lee igual: <c>new DateTime(1970,1,1).AddSeconds(x)</c>,
    /// sin zona. Antes se la tomaba como UTC y los ensayos quedaban corridos tres
    /// horas. La zona la pone <see cref="InstrumentClock"/>, como en los demás equipos.
    /// </summary>
    private static DateTimeOffset? UnixDate(XElement parent, string name)
    {
        var value = DoubleOrZero(parent, name);
        if (value <= 0 || value > 253402300799.0)
            return null;

        try
        {
            var wallClock = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddSeconds((long)value);
            return InstrumentClock.ToInstant(wallClock);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
