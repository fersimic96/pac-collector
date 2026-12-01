using System.Globalization;
using System.Text;
using System.Text.Json;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Plugins.Builtin;

namespace PacCollector.Infrastructure.Plugins;

// parsea el json LIMS Ethernet del equipo y extrae cada campo por nombre
public sealed class PacFamilyPlugin : IMessageInterpreter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static readonly HashSet<string> ReservedKeys = new(StringComparer.Ordinal)
    {
        "AnalyzerType", "AnalyzerSerialNumber", "SampleIdentifier",
        "OperatorId", "ProgramName",
        "StartRunDate", "StartRunTime", "EndRunDate", "EndRunTime",
        "IBP", "FBP", "Residue", "Recovery", "FBPvolume",
        "EndOfTest", "DuringRunAlarm",
    };

    private readonly PacInstrumentSpec _spec;
    private readonly IReadOnlyDictionary<string, FieldMeta> _fields;

    public PacFamilyPlugin(PacInstrumentSpec spec)
    {
        _spec = spec;
        var fields = new Dictionary<string, FieldMeta>(StringComparer.Ordinal);
        foreach (var f in BuiltinSpecs.CommonFields)
            fields[f.Key] = new FieldMeta(f.Label, f.Unit, f.Group);
        foreach (var f in spec.FieldSpecs)
            fields[f.Key] = new FieldMeta(f.Label, f.Unit, f.Group);
        _fields = fields;
    }

    public string Id => _spec.PluginId;
    public string DisplayName => _spec.DisplayName;
    public string Version => _spec.Version;
    public string Vendor => _spec.Vendor;
    public IReadOnlyList<string> SupportedTypes => new[] { _spec.AnalyzerType };
    public IReadOnlyDictionary<string, FieldMeta> FieldDescriptions => _fields;
    public InstrumentTypePresentation Presentation => _spec.Distillation
        ? InstrumentTypePresentation.Distillation
        : new InstrumentTypePresentation(
            string.IsNullOrWhiteSpace(_spec.Visualization) ? "none" : _spec.Visualization,
            _spec.PrimaryKeys ?? new List<string>(), _spec.PrimaryLabel ?? "", _spec.PrimaryUnit ?? "");

    public Sample ParseMessage(ReadOnlyMemory<byte> raw, string? sourceIp, DateTimeOffset receivedAt)
    {
        var rawText = MessageText.Decode(raw.Span);

        JsonDocument doc;
        try { doc = JsonDocument.Parse(rawText); }
        catch (JsonException e)
        {
            throw new MalformedMessageException($"invalid JSON: {e.Message}");
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (_spec.Message.IsLabelValueList)
                return ParseLabelValueList(root, rawText, sourceIp, receivedAt);

            var analyzerType = TryGetString(root, "AnalyzerType") ?? _spec.AnalyzerType;

            // DataDictionary o campos en root (sin AnalyzerType)
            var dd = ExtractDataDictionary(root);
            if (dd is null)
                throw new MalformedMessageException("no DataDictionary or root fields");

            var serialRaw = DdString(dd, "AnalyzerSerialNumber")
                ?? throw new MalformedMessageException("missing AnalyzerSerialNumber");
            var serial = AnalyzerSerial.Create(serialRaw);

            var sampleIdentifier = DdString(dd, "SampleIdentifier") ?? "";
            var operator_ = DdString(dd, "OperatorId");
            var program = DdString(dd, "ProgramName");

            var startAt = ParsePacDateTime(DdString(dd, "StartRunDate"), DdString(dd, "StartRunTime"));
            var endAt = ParsePacDateTime(DdString(dd, "EndRunDate"), DdString(dd, "EndRunTime"));

            // lo que no se pueda leer no se pierde: queda el texto original y un aviso
            var warnings = new List<string>();
            var unreadable = new Dictionary<string, string>(StringComparer.Ordinal);
            var ibp = DdNumber(dd, "IBP", warnings, unreadable);
            var fbp = DdNumber(dd, "FBP", warnings, unreadable);
            var residue = DdNumber(dd, "Residue", warnings, unreadable);
            var recovery = DdNumber(dd, "Recovery", warnings, unreadable);
            var fbpVolume = DdNumber(dd, "FBPvolume", warnings, unreadable);

            var endOfTestStr = DdString(dd, "EndOfTest");
            bool? endOfTest = endOfTestStr is null
                ? null
                : endOfTestStr.Trim() == "1" || endOfTestStr.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

            ulong? alarmBitmask = null;
            if (DdString(dd, "DuringRunAlarm") is { } alarm
                && ulong.TryParse(alarm.Trim(), NumberStyles.Integer, Inv, out var a))
                alarmBitmask = a;

            var points = new List<CurvePoint>();
            foreach (var (key, val) in dd)
            {
                if (!key.StartsWith("Recovered_", StringComparison.Ordinal)) continue;
                var rest = key["Recovered_".Length..];
                if (!PacNumber.TryParse(rest, out var pct)) continue;
                if (val is not string vs || vs.Trim().Length == 0) continue;
                if (!ParsePacNumber(vs, out var temp))
                {
                    warnings.Add($"{key}: el valor '{vs.Trim()}' no es un número; ese punto no entró en la curva");
                    unreadable[key] = vs.Trim();
                    continue;
                }
                points.Add(new CurvePoint(pct, temp));
            }
            points.Sort((x, y) => x.PctRecovered.CompareTo(y.PctRecovered));
            var curve = DistillationCurve.CreateSkippingInvalid(points, out var skippedPoints);
            if (skippedPoints > 0)
                warnings.Add($"{skippedPoints} punto(s) de la curva estaban fuera de rango y se descartaron");

            var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, val) in dd)
            {
                if (ReservedKeys.Contains(key)) continue;
                if (key.StartsWith("Recovered_", StringComparison.Ordinal)) continue;
                extra[key] = val switch
                {
                    string s => s.Trim(),
                    _ => val?.ToString() ?? "",
                };
            }

            foreach (var (key, text) in unreadable) extra[key] = text;

            return new Sample
            {
                Uuid = Guid.NewGuid().ToString(),
                Serial = serial,
                AnalyzerType = analyzerType,
                SampleIdentifier = sampleIdentifier,
                Operator = operator_,
                Program = program,
                StartAt = startAt,
                EndAt = endAt,
                Ibp = ibp,
                Fbp = fbp,
                Residue = residue,
                Recovery = recovery,
                FbpVolume = fbpVolume,
                EndOfTest = endOfTest,
                AlarmBitmask = alarmBitmask,
                Curve = curve,
                Extra = extra,
                SourceIp = sourceIp,
                ReceivedAt = receivedAt,
                RawJson = rawText,
                IsDistillation = _spec.Distillation,
                Warnings = warnings,
            };
        }
    }

    // ── helpers ──

    // formato "labelValueList": un objeto con los datos generales y una lista de
    // resultados {etiqueta, unidad, valor}. Los nombres de cada cosa salen de la
    // especificacion del equipo.
    private Sample ParseLabelValueList(JsonElement root, string rawText, string? sourceIp, DateTimeOffset receivedAt)
    {
        var fmt = _spec.Message;
        if (root.ValueKind != JsonValueKind.Object)
            throw new MalformedMessageException("the message is not a JSON object");
        if (!root.TryGetProperty(fmt.MetadataObject, out var meta) || meta.ValueKind != JsonValueKind.Object)
            throw new MalformedMessageException($"missing {fmt.MetadataObject}");
        if (!root.TryGetProperty(fmt.DataList, out var list) || list.ValueKind != JsonValueKind.Array)
            throw new MalformedMessageException($"missing {fmt.DataList}");

        var metadata = JsonObjectToDict(meta);
        var serialRaw = DdString(metadata, fmt.SerialField)
            ?? throw new MalformedMessageException($"missing {fmt.MetadataObject}.{fmt.SerialField}");
        var serial = AnalyzerSerial.Create(serialRaw);

        var extra = new SortedDictionary<string, string>(StringComparer.Ordinal);

        // datos generales que no tienen lugar propio en la muestra
        var used = new HashSet<string>(StringComparer.Ordinal)
        {
            fmt.SerialField, fmt.SampleIdField, fmt.OperatorField, fmt.ProgramField, fmt.StartTimeField,
        };
        foreach (var (key, val) in metadata)
        {
            if (used.Contains(key)) continue;
            if (val is string text && text.Trim().Length > 0) extra[key] = text.Trim();
        }

        double? ibp = null, fbp = null;
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var label = TryGetString(item, fmt.LabelField)?.Trim();
            if (string.IsNullOrEmpty(label)) continue;
            var value = (JsonObjectToDict(item).GetValueOrDefault(fmt.ValueField) as string)?.Trim() ?? "";

            if (label == fmt.IbpLabel && ParsePacNumber(value, out var i)) ibp = i;
            else if (label == fmt.FbpLabel && ParsePacNumber(value, out var f)) fbp = f;
            extra[label] = value;
        }

        return new Sample
        {
            Uuid = Guid.NewGuid().ToString(),
            Serial = serial,
            AnalyzerType = TryGetString(root, "AnalyzerType")?.Trim() is { Length: > 0 } t ? t : _spec.AnalyzerType,
            SampleIdentifier = DdString(metadata, fmt.SampleIdField) ?? "",
            Operator = DdString(metadata, fmt.OperatorField),
            Program = DdString(metadata, fmt.ProgramField),
            StartAt = ParseIsoLocal(DdString(metadata, fmt.StartTimeField)),
            Ibp = ibp,
            Fbp = fbp,
            Curve = DistillationCurve.Empty(),
            Extra = extra,
            SourceIp = sourceIp,
            ReceivedAt = receivedAt,
            RawJson = rawText,
            IsDistillation = _spec.Distillation,
        };
    }

    // fecha y hora en formato ISO ("2026-11-20T12:11:40"). Si no trae zona horaria
    // es la hora local del equipo: se le pone la zona de la maquina donde corre el
    // programa, que esta en el mismo laboratorio.
    private static DateTimeOffset? ParseIsoLocal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateTime.TryParse(text, Inv, DateTimeStyles.RoundtripKind, out var dt)) return null;
        return dt.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(dt, TimeSpan.Zero),
            DateTimeKind.Local => new DateTimeOffset(dt),
            _ => InstrumentClock.ToInstant(dt),
        };
    }

    // los valores del DataDictionary son strings o numeros; los normalizo a object para iterar
    private Dictionary<string, object?>? ExtractDataDictionary(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty(_spec.Message.DataObject, out var ddEl) && ddEl.ValueKind == JsonValueKind.Object)
            return JsonObjectToDict(ddEl);

        // sin DataDictionary: usa el root menos AnalyzerType
        var d = JsonObjectToDict(root);
        d.Remove("AnalyzerType");
        return d.Count > 0 ? d : null;
    }

    private static Dictionary<string, object?> JsonObjectToDict(JsonElement obj)
    {
        var d = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var prop in obj.EnumerateObject())
        {
            d[prop.Name] = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.Number => prop.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => prop.Value.GetRawText(),
            };
        }
        return d;
    }

    private static string? TryGetString(JsonElement obj, string key)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        if (!obj.TryGetProperty(key, out var v)) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static string? DdString(Dictionary<string, object?> dd, string key)
    {
        if (!dd.TryGetValue(key, out var v) || v is not string s) return null;
        var t = s.Trim();
        return t.Length == 0 ? null : t;
    }

    private static double? DdDouble(Dictionary<string, object?> dd, string key)
    {
        if (!dd.TryGetValue(key, out var v) || v is not string s) return null;
        return ParsePacNumber(s, out var d) ? d : null;
    }

    // lee un valor que tiene que ser un numero. Si tiene algo escrito que no es un
    // numero ("---", "N/D"), deja el texto original y un aviso en vez de perderlo.
    private static double? DdNumber(
        Dictionary<string, object?> dd, string key, List<string> warnings, Dictionary<string, string> unreadable)
    {
        if (!dd.TryGetValue(key, out var v) || v is not string s || s.Trim().Length == 0) return null;
        if (ParsePacNumber(s, out var d)) return d;
        warnings.Add($"{key}: el valor '{s.Trim()}' no es un número; se guardó como texto");
        unreadable[key] = s.Trim();
        return null;
    }

    private static bool ParsePacNumber(string raw, out double value)
        => PacNumber.TryParse(raw, out value);

    // formato PAC: "25 Apr 2026" + "14:45" → "25 Apr 2026 14:45" parseado en cultura invariante
    private static DateTimeOffset? ParsePacDateTime(string? date, string? time)
    {
        if (string.IsNullOrWhiteSpace(date) || string.IsNullOrWhiteSpace(time)) return null;
        var combined = $"{date.Trim()} {time.Trim()}";
        if (DateTime.TryParseExact(
                combined,
                ["d MMM yyyy H:mm", "d MMM yyyy HH:mm"],
                Inv,
                DateTimeStyles.AllowInnerWhite,
                out var dt))
            return InstrumentClock.ToInstant(dt);   // hora del reloj del equipo, no UTC
        return null;
    }
}
