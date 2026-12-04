using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Infrastructure.Network.Poll;

// UN PROTOCOLO DE CONSULTA ARMADO DESDE UNA FICHA (PollSpec). Hace para cualquier
// equipo lo que OptiDistPollProtocol hace para el OptiDist: da la etiqueta y los
// pedidos, lee el estado y convierte el resultado en una muestra. Que campo es
// cada cosa lo dice la ficha; aca no se nombra a ningun equipo.
public sealed class ConfigurablePollProtocol : IPollProtocol
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly PollSpec _spec;

    public ConfigurablePollProtocol(PollSpec spec)
    {
        var errors = PollSpecLoader.Check(spec);
        if (errors.Count > 0)
            throw new ConfigInvalidException("poll_spec", $"{spec.PluginId}: {string.Join("; ", errors)}");
        _spec = spec;
    }

    public string AnalyzerType => _spec.AnalyzerType;
    public string RootTag => _spec.Poll.RootTag;

    // Los pedidos se arman aca, siempre iguales: lo unico que pone la ficha es la
    // etiqueta, y ya se reviso que sea una sola palabra.
    public string StatusRequest => Request("Get", "PollStatus");
    public string ResultRequest => Request("Get", "Result");

    // la confirmacion del resultado guardado. La ficha solo dice si el equipo la
    // necesita ("resultAck": true); el texto del mensaje no se puede cambiar.
    public string? AckRequest => _spec.Poll.ResultAck ? Request("Set", "ResultAck") : null;

    private string Request(string command, string argument)
        => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><{RootTag} version=\"1\"><Request><command>{command}</command><argument>{argument}</argument></Request></{RootTag}>";

    public PollStatusReading ReadStatus(string statusXml)
    {
        var status = Section(statusXml, _spec.Poll.Status.Element);
        var s = _spec.Poll.Status;
        var newDataText = Text(status, s.NewDataField);
        var newData = ulong.TryParse(newDataText, NumberStyles.Integer, Inv, out var bits) ? bits : 0UL;
        // la firma del aviso: el numero de novedades y los campos que nombre la ficha
        var marker = string.Join("|", new[] { newDataText }.Concat(s.ResultMarkerFields.Select(field => Text(status, field))));
        return new PollStatusReading(
            SerialNumber: Text(status, s.SerialField),
            StatusText: s.StatusTextField.Length > 0 ? Text(status, s.StatusTextField) : string.Empty,
            HasNewResult: (newData & (1UL << s.NewResultBit)) != 0,
            ResultMarker: marker);
    }

    public string ReadSampleId(string resultXml)
        => Text(Section(resultXml, _spec.Poll.Result.Element), _spec.Poll.Result.SampleIdField);

    public IPollResultInterpreter CreateInterpreter() => new Interpreter(this);

    // convierte el XML de resultado en una muestra, segun la ficha
    internal Sample ToSample(string resultXml, string? sourceIp, DateTimeOffset receivedAt)
    {
        var r = _spec.Poll.Result;
        var result = Section(resultXml, r.Element);

        var serial = Text(result, r.SerialField);
        if (string.IsNullOrWhiteSpace(serial))
            throw new MalformedMessageException($"el resultado de {AnalyzerType} no trae el número de serie ({r.SerialField})");

        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        foreach (var value in r.Values)
        {
            var text = Text(result, value.Field);
            if (text.Length == 0 || r.NoDataValues.Contains(text)) continue;          // el equipo no tiene ese dato

            if (value.DivideBy is not { } divisor)
            {
                extra[value.Key] = text;                                              // un texto: va como llego
                continue;
            }
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out var raw))
            {
                warnings.Add($"{value.Key}: el equipo mandó \"{text}\", que no es un número");
                continue;
            }
            if (value.OmitIfZero && raw == 0m) continue;                              // 0 = no se midio
            // en decimal: 57000 / 1000 da 57 exacto, sin decimales de mas
            var scaled = raw / divisor;
            extra[value.Key] = value.Decimals is { } decimals
                ? Math.Round(scaled, decimals, MidpointRounding.AwayFromZero).ToString("F" + decimals, Inv)
                : scaled.ToString("0.############", Inv);
        }

        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in _spec.FieldSpecs)
            if (field.Unit.Length > 0 && extra.ContainsKey(field.Key)) units[field.Key] = field.Unit;

        return new Sample
        {
            Uuid = Guid.NewGuid().ToString(),
            Serial = AnalyzerSerial.Create(serial),
            AnalyzerType = AnalyzerType,
            SampleIdentifier = Text(result, r.SampleIdField),
            Operator = NullIfBlank(r.OperatorField.Length > 0 ? Text(result, r.OperatorField) : null),
            Program = NullIfBlank(r.ProgramField.Length > 0 ? Text(result, r.ProgramField) : null),
            StartAt = r.StartTimeField.Length > 0 ? InstrumentTime(Text(result, r.StartTimeField)) : null,
            EndAt = r.EndTimeField.Length > 0 ? InstrumentTime(Text(result, r.EndTimeField)) : null,
            Curve = DistillationCurve.Empty(),
            Extra = extra,
            Units = units,
            Warnings = warnings,
            SourceIp = sourceIp,
            ReceivedAt = receivedAt,
            RawJson = resultXml,
            RawFormat = "xml",
        };
    }

    // ── lectura del XML ─────────────────────────────────────────────────────

    private XElement Section(string xml, string name)
    {
        XDocument doc;
        try
        {
            // sin DTD ni entidades externas: es texto que llega por la red
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            doc = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new MalformedMessageException($"la respuesta de {AnalyzerType} no es un XML válido: {e.Message}");
        }
        if (doc.Root is null || doc.Root.Name.LocalName != RootTag)
            throw new MalformedMessageException($"la respuesta no viene envuelta en <{RootTag}>: no es de un {AnalyzerType}");
        return doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == name)
               ?? throw new MalformedMessageException($"la respuesta de {AnalyzerType} no trae la sección <{name}>");
    }

    // el texto de un campo. "Product/achStandardName" entra primero en la seccion Product.
    private static string Text(XElement section, string path)
    {
        XElement? current = section;
        foreach (var name in path.Split('/'))
        {
            current = current?.Elements().FirstOrDefault(e => e.Name.LocalName == name);
            if (current is null) return string.Empty;
        }
        return current!.Value.Trim();
    }

    // Segundos desde el 1/1/1970 contados en el reloj del equipo, que marca la hora
    // local del laboratorio (no UTC). Igual que en el OptiDist.
    private static DateTimeOffset? InstrumentTime(string text)
    {
        if (!long.TryParse(text, NumberStyles.Integer, Inv, out var seconds) || seconds <= 0 || seconds > 253402300799L) return null;
        return InstrumentClock.ToInstant(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddSeconds(seconds));
    }

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // el interprete: lo que se registra como plugin, para que figure en la pantalla
    // de plugins y la muestra se guarde por el camino comun
    private sealed class Interpreter : IPollResultInterpreter
    {
        private readonly ConfigurablePollProtocol _protocol;
        private readonly IReadOnlyDictionary<string, FieldMeta> _fields;

        public Interpreter(ConfigurablePollProtocol protocol)
        {
            _protocol = protocol;
            _fields = protocol._spec.FieldSpecs.ToDictionary(f => f.Key, f => new FieldMeta(f.Label, f.Unit, f.Group), StringComparer.Ordinal);
        }

        public string Id => _protocol._spec.PluginId;
        public string DisplayName => _protocol._spec.DisplayName;
        public string Version => _protocol._spec.Version;
        public string Vendor => _protocol._spec.Vendor;
        public IReadOnlyList<string> SupportedTypes => new[] { _protocol.AnalyzerType };
        public IReadOnlyDictionary<string, FieldMeta> FieldDescriptions => _fields;

        public InstrumentTypePresentation Presentation => new(
            _protocol._spec.Visualization, _protocol._spec.PrimaryKeys, _protocol._spec.PrimaryLabel, _protocol._spec.PrimaryUnit);

        public Sample ParseMessage(ReadOnlyMemory<byte> raw, string? sourceIp, DateTimeOffset receivedAt)
            => _protocol.ToSample(MessageText.Decode(raw.Span), sourceIp, receivedAt);
    }
}
