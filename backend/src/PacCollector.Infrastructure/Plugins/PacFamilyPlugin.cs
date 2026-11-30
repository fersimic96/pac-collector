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

    private readonly PacInstrumentSpec _spec;
    private readonly IReadOnlyDictionary<string, FieldMeta> _fields;
    // donde esta cada dato en el mensaje: sale de la especificacion del equipo
    private readonly PacFieldMap _map;
    // claves que tienen lugar propio en la muestra
    private readonly HashSet<string> _reserved;

    public PacFamilyPlugin(PacInstrumentSpec spec)
    {
        _spec = spec;
        var fields = new Dictionary<string, FieldMeta>(StringComparer.Ordinal);
        foreach (var f in BuiltinSpecs.CommonFields)
            fields[f.Key] = new FieldMeta(f.Label, f.Unit, f.Group);
        foreach (var f in spec.FieldSpecs)
            fields[f.Key] = new FieldMeta(f.Label, f.Unit, f.Group);
        _fields = fields;
        _map = spec.Message?.Fields ?? new PacFieldMap();
        _reserved = new HashSet<string>(_map.All(), StringComparer.Ordinal) { TypeField };
    }

    private string TypeField => string.IsNullOrWhiteSpace(_spec.Message?.TypeField) ? "AnalyzerType" : _spec.Message!.TypeField;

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

            var analyzerType = TryGetString(root, TypeField) ?? _spec.AnalyzerType;

            // DataDictionary o campos en root (sin AnalyzerType)
            var dd = ExtractDataDictionary(root);
            if (dd is null)
                throw new MalformedMessageException("no DataDictionary or root fields");

            var serialRaw = DdString(dd, _map.Serial)
                ?? throw new MalformedMessageException($"missing {_map.Serial}");
            var serial = AnalyzerSerial.Create(serialRaw);

            var sampleIdentifier = DdString(dd, _map.SampleId) ?? "";
            var operator_ = DdString(dd, _map.Operator);
            var program = DdString(dd, _map.Program);

            var startAt = ParsePacDateTime(DdString(dd, _map.StartDate), DdString(dd, _map.StartTime));
            var endAt = ParsePacDateTime(DdString(dd, _map.EndDate), DdString(dd, _map.EndTime));

            // lo que no se pueda leer no se pierde: queda el texto original y un aviso
            var warnings = new List<string>();
            var unreadable = new Dictionary<string, string>(StringComparer.Ordinal);
            var ibp = DdNumber(dd, _map.Ibp, warnings, unreadable);
            var fbp = DdNumber(dd, _map.Fbp, warnings, unreadable);
            var residue = DdNumber(dd, _map.Residue, warnings, unreadable);
            var recovery = DdNumber(dd, _map.Recovery, warnings, unreadable);
            var fbpVolume = DdNumber(dd, _map.FbpVolume, warnings, unreadable);

            var endOfTestStr = DdString(dd, _map.EndOfTest);
            bool? endOfTest = endOfTestStr is null
                ? null
                : endOfTestStr.Trim() == "1" || endOfTestStr.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

            ulong? alarmBitmask = null;
            if (DdString(dd, _map.Alarm) is { } alarm
                && ulong.TryParse(alarm.Trim(), NumberStyles.Integer, Inv, out var a))
                alarmBitmask = a;

            var points = new List<CurvePoint>();
            foreach (var (key, val) in dd)
            {
                if (!IsCurveKey(key)) continue;
                var rest = key[_map.CurvePrefix.Length..];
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
                if (_reserved.Contains(key)) continue;
                if (IsCurveKey(key)) continue;
                extra[key] = val switch
                {
                    string s => s.Trim(),
                    _ => val?.ToString() ?? "",
                };
            }

            foreach (var (key, text) in unreadable) extra[key] = text;

            // la especificacion declara campos que el mensaje no trae: casi seguro es la
            // especificacion de otro equipo, o tiene mal escritos los nombres
            if (NoDeclaredKeyPresent(dd))
                warnings.Add($"ninguno de los campos que declara el plugin {_spec.PluginId} aparece en el mensaje; revisar su especificación");

            // unidad de temperatura que informa el equipo. Los archivos rotulan °C: si el
            // equipo trabaja en otra unidad tiene que quedar avisado, no escondido.
            var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(_map.TemperatureUnit) && DdString(dd, _map.TemperatureUnit) is { } tempUnit)
            {
                foreach (var key in new[] { _map.Ibp, _map.Fbp }.Where(k => !string.IsNullOrWhiteSpace(k))) units[key] = tempUnit;
                var normalized = tempUnit.Replace("°", "").Trim();
                if (!normalized.Equals("C", StringComparison.OrdinalIgnoreCase) && !normalized.Equals("Celsius", StringComparison.OrdinalIgnoreCase))
                    warnings.Add($"el equipo informa las temperaturas en '{tempUnit}'; los archivos de salida las rotulan °C");
            }

            AddSpecUnits(units, dd.Keys);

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
                Units = units,
                SourceIp = sourceIp,
                ReceivedAt = receivedAt,
                RawJson = rawText,
                IsDistillation = _spec.Distillation,
                Warnings = warnings,
            };
        }
    }

    // ── helpers ──

    // para cada dato presente: si el equipo no informo su unidad, vale la que declara la
    // especificacion de este tipo de equipo. La que informo el equipo no se pisa.
    private void AddSpecUnits(SortedDictionary<string, string> units, IEnumerable<string> presentKeys)
    {
        foreach (var key in presentKeys)
            if (!units.ContainsKey(key) && _fields.TryGetValue(key, out var meta) && !string.IsNullOrWhiteSpace(meta.Unit))
                units[key] = meta.Unit;
    }

    private bool IsCurveKey(string key)
        => !string.IsNullOrEmpty(_map.CurvePrefix) && key.StartsWith(_map.CurvePrefix, StringComparison.Ordinal);

    // true si la especificacion declara campos de resultado y el mensaje no trae ninguno:
    // ni los declarados en fieldSpecs, ni los mapeados, ni puntos de curva
    private bool NoDeclaredKeyPresent(Dictionary<string, object?> dd)
    {
        if (_spec.FieldSpecs.Count == 0) return false;
        if (_spec.FieldSpecs.Any(f => dd.ContainsKey(f.Key))) return false;
        var results = new[] { _map.Ibp, _map.Fbp, _map.Residue, _map.Recovery, _map.FbpVolume };
        if (results.Any(k => !string.IsNullOrWhiteSpace(k) && dd.ContainsKey(k))) return false;
        return !dd.Keys.Any(IsCurveKey);
    }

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
        var units = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var label = TryGetString(item, fmt.LabelField)?.Trim();
            if (string.IsNullOrEmpty(label)) continue;
            var fields = JsonObjectToDict(item);
            var value = (fields.GetValueOrDefault(fmt.ValueField) as string)?.Trim() ?? "";
            // la unidad que informa el equipo para este resultado (antes se descartaba)
            if ((fields.GetValueOrDefault(fmt.UnitField) as string)?.Trim() is { Length: > 0 } unit) units[label] = unit;

            if (label == fmt.IbpLabel && ParsePacNumber(value, out var i)) ibp = i;
            else if (label == fmt.FbpLabel && ParsePacNumber(value, out var f)) fbp = f;
            extra[label] = value;
        }

        AddSpecUnits(units, extra.Keys);

        return new Sample
        {
            Uuid = Guid.NewGuid().ToString(),
            Serial = serial,
            AnalyzerType = TryGetString(root, TypeField)?.Trim() is { Length: > 0 } t ? t : _spec.AnalyzerType,
            SampleIdentifier = DdString(metadata, fmt.SampleIdField) ?? "",
            Operator = DdString(metadata, fmt.OperatorField),
            Program = DdString(metadata, fmt.ProgramField),
            StartAt = ParseIsoLocal(DdString(metadata, fmt.StartTimeField)),
            Ibp = ibp,
            Fbp = fbp,
            Curve = DistillationCurve.Empty(),
            Extra = extra,
            Units = units,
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
        d.Remove(TypeField);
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
    private DateTimeOffset? ParsePacDateTime(string? date, string? time)
    {
        if (string.IsNullOrWhiteSpace(date) || string.IsNullOrWhiteSpace(time)) return null;
        var combined = $"{date.Trim()} {time.Trim()}";
        if (DateTime.TryParseExact(
                combined,
                _map.DateTimeFormats.ToArray(),
                Inv,
                DateTimeStyles.AllowInnerWhite,
                out var dt))
            return InstrumentClock.ToInstant(dt);   // hora del reloj del equipo, no UTC
        return null;
    }
}
