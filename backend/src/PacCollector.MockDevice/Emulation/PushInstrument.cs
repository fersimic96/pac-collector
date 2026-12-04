using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PacCollector.MockDevice.Emulation;

// EL ENVIO POR RED ("LIMS Ethernet"), del lado del equipo:
//
//   1. el equipo manda un aviso por UDP (tres bytes: 01 02 03) al puerto 3000
//   2. el programa contesta "ACK <direccion> <puerto>"
//   3. el equipo abre una conexion TCP a esa direccion y puerto
//   4. manda el resultado en JSON
//   5. el programa contesta {"Error":"","SaveCheckSum":"XXXX"}
//
// Hay dos formas de mandar el JSON:
//   - la familia PAC (OptiPMD, OptiCPP...): termina con un byte 00 y cierra su mitad
//   - el OptiFuel: sin el byte 00, y deja la conexion abierta hasta que le contestan
internal static partial class LimsClient
{
    public static readonly byte[] Beacon = [0x01, 0x02, 0x03];

    // codigos: 0 bien, 3 sin ACK, 4 ACK mal formado, 5 rechazado (NACK), 6 sin respuesta,
    // 7 la suma de control no coincide, 8 no se pudo conectar
    public sealed record Result(int Code, string Detail, string Response);

    public static async Task<Result> SendAsync(
        string target, int udpPort, byte[] payload, bool sendNul, bool keepOpen, int timeoutMs,
        Action<string>? log = null, CancellationToken ct = default)
    {
        // 1. aviso por UDP desde un puerto cualquiera
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        var targetAddress = await ResolveAsync(target, ct);
        await udp.SendAsync(Beacon, new IPEndPoint(targetAddress, udpPort), ct);
        log?.Invoke($"aviso UDP [01 02 03] -> {targetAddress}:{udpPort}");

        // 2. esperar el ACK
        UdpReceiveResult ack;
        using (var ackTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            ackTimeout.CancelAfter(timeoutMs);
            try
            {
                ack = await udp.ReceiveAsync(ackTimeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new Result(3, $"el programa no contesto el aviso en {timeoutMs} ms", string.Empty);
            }
        }
        var ackText = Encoding.UTF8.GetString(ack.Buffer);
        log?.Invoke($"respuesta al aviso: \"{ackText.Trim()}\"");
        var match = AckRegex().Match(ackText);
        if (!match.Success) return new Result(4, $"la respuesta al aviso no es \"ACK direccion puerto\": \"{ackText}\"", string.Empty);
        var tcpHost = match.Groups[1].Value;
        var tcpPort = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);

        // 3. conexion TCP adonde dijo el programa
        using var tcp = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            connectTimeout.CancelAfter(timeoutMs);
            await tcp.ConnectAsync(tcpHost, tcpPort, connectTimeout.Token);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new Result(8, $"no se pudo conectar a {tcpHost}:{tcpPort}: {ex.Message}", string.Empty);
        }
        await using var stream = tcp.GetStream();

        // 4. el resultado
        await stream.WriteAsync(payload, ct);
        if (sendNul) await stream.WriteAsync(new byte[] { 0x00 }, ct);
        await stream.FlushAsync(ct);
        if (!keepOpen) tcp.Client.Shutdown(SocketShutdown.Send);
        log?.Invoke($"enviados {payload.Length} bytes de JSON{(sendNul ? " + byte 00" : " (sin byte 00)")}{(keepOpen ? ", conexion abierta" : string.Empty)}");

        // 5. la respuesta. Con la conexion abierta el programa no la cierra: alcanza con que
        //    llegue un JSON completo.
        var response = new MemoryStream();
        var buffer = new byte[4096];
        using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            readTimeout.CancelAfter(timeoutMs);
            try
            {
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, readTimeout.Token);
                    if (read == 0) break;
                    response.Write(buffer, 0, read);
                    if (keepOpen && Encoding.UTF8.GetString(response.ToArray()).TrimEnd('\0', ' ', '\r', '\n').EndsWith('}')) break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* se evalua lo que haya llegado */ }
            catch (IOException) { /* el programa corto: se evalua lo que haya llegado */ }
        }

        var responseText = Encoding.UTF8.GetString(response.ToArray()).Trim('\0', ' ', '\r', '\n');
        log?.Invoke($"respuesta del programa: {responseText}");
        if (responseText.Length == 0) return new Result(6, "el programa no respondio nada", responseText);
        if (responseText.Contains("NACK", StringComparison.OrdinalIgnoreCase)) return new Result(5, "el programa rechazo el resultado (NACK)", responseText);

        // la suma de control que devuelve el programa tiene que ser la de lo que se mando
        var sent = Checksum(payload);
        var received = ChecksumRegex().Match(responseText);
        if (!received.Success) return new Result(7, "la respuesta no trae SaveCheckSum", responseText);
        if (!string.Equals(received.Groups[1].Value, sent, StringComparison.OrdinalIgnoreCase))
            return new Result(7, $"el programa devolvio la suma {received.Groups[1].Value} y lo enviado suma {sent}", responseText);
        return new Result(0, "recibido por el programa", responseText);
    }

    // la suma de control del protocolo: complemento a dos de la suma de los bytes, en 4 digitos hexadecimales
    public static string Checksum(ReadOnlySpan<byte> bytes)
    {
        uint sum = 0;
        foreach (var b in bytes) sum = (sum + b) & 0xFF;
        return $"{((sum ^ 0xFF) + 1) & 0xFF:X4}";
    }

    public static async Task<IPAddress> ResolveAsync(string target, CancellationToken ct = default)
    {
        if (IPAddress.TryParse(target, out var ip)) return ip;
        var addresses = await Dns.GetHostAddressesAsync(target, ct);
        return Array.Find(addresses, a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.First();
    }

    [GeneratedRegex(@"^ACK\s+(\S+)\s+(\d+)\s*$")]
    private static partial Regex AckRegex();

    [GeneratedRegex("\"SaveCheckSum\"\\s*:\\s*\"([0-9A-Fa-f]+)\"")]
    private static partial Regex ChecksumRegex();
}

// COMO ARMA SU MENSAJE CADA TIPO DE EQUIPO QUE ENVIA SOLO
internal sealed record PushModel(
    string Model,
    string AnalyzerType,
    // el OptiFuel no manda el byte 00 final y deja la conexion abierta
    bool SendNul,
    bool KeepOpen,
    Func<PushInstrument, RunInfo, byte[]> BuildPayload)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // La familia PAC manda {"AnalyzerType": "...", "DataDictionary": { clave: valor }}.
    // Todos los valores viajan como texto. La fecha va como "5 Dec 2026" y la hora como "14:05".
    private static PushModel Family(string model, string analyzerType, string program, Func<RunInfo, IEnumerable<(string Key, string Value)>> results)
        => new(model, analyzerType, SendNul: true, KeepOpen: false, BuildPayload: (device, run) =>
        {
            var data = new Dictionary<string, string>
            {
                ["AnalyzerSerialNumber"] = device.Serial,
                ["SampleIdentifier"] = run.SampleId,
                ["OperatorId"] = run.Operator,
                ["ProgramName"] = program,
                ["StartRunDate"] = run.Start.ToString("d MMM yyyy", Inv),
                ["StartRunTime"] = run.Start.ToString("HH:mm", Inv),
                ["EndRunDate"] = run.End.ToString("d MMM yyyy", Inv),
                ["EndRunTime"] = run.End.ToString("HH:mm", Inv),
                ["FirmwareVersion"] = "3.02",
                ["TemperatureUnit"] = "Celsius",
                ["DuringRunAlarm"] = "0",
            };
            foreach (var (key, value) in results(run)) data[key] = value;
            var message = new Dictionary<string, object> { ["AnalyzerType"] = analyzerType, ["DataDictionary"] = data };
            return JsonSerializer.SerializeToUtf8Bytes(message);
        });

    // un numero que cambia un poco de un ensayo al otro, para que no salgan todos iguales
    private static string Vary(double value, RunInfo run, double step, string format = "0.0")
        => (value + run.Number % 7 * step).ToString(format, Inv);

    public static PushModel OptiPmd { get; } = Family("optipmd", "OptiPMD", "ASTM D7345", run =>
    {
        var list = new List<(string, string)>
        {
            ("IBP", Vary(151.5, run, 0.4)), ("FBP", Vary(260.7, run, 0.6)), ("FBPvolume", "97.6"),
            ("Residue", "1.3"), ("Recovery", "98.1"), ("EndOfTest", "1"),
            ("ThermoCorrelation", "0.998"), ("HeatingAdjustment", "0"), ("CorrelationProduct", "Auto"),
            ("StartTemperatureLimit", "40.0"), ("VolumeSpecification", "0"), ("TemperatureSpecification", "0"), ("Ethanol", "0"),
        };
        // la curva: temperatura a cada porcentaje recuperado
        var curve = new (int Pct, double Temp)[]
        {
            (5, 167.0), (10, 174.0), (20, 184.5), (30, 193.0), (40, 201.5), (50, 209.5),
            (60, 218.0), (70, 227.0), (80, 237.5), (90, 249.0), (95, 256.0),
        };
        foreach (var (pct, temp) in curve) list.Add(($"Recovered_{pct:D4}", Vary(temp, run, 0.5)));
        return list;
    });

    public static PushModel OptiCpp { get; } = Family("opticpp", "OptiCPP", "ASTM D2500", run => new[]
    {
        ("Cloud_Result", Vary(-6.1, run, 0.2)), ("Cloud_StepNum", "2"), ("Cloud_ResultTime", "45"),
        ("CloudpointResult", "-6"), ("CloudpointSpec", "0"), ("Cloudpoint_EndOfTest", "1"),
        ("ExpectedCloud_point", "-5"), ("NotroundedCloud_point", Vary(-6.1, run, 0.2)), ("SampleType", "0"),
    });

    public static PushModel OptiFzp { get; } = Family("optifzp", "OptiFZP", "ASTM D7153", run => new[]
    {
        ("Freeze", Vary(-52.3, run, 0.3)), ("SampleType", "0"),
    });

    public static PushModel OptiFpp { get; } = Family("optifpp", "OptiFPP", "ASTM D6371", run => new[]
    {
        ("Cfpp_Result", Vary(-12, run, 1, "0")), ("Cfpp_ResultTime", "38"), ("Cfpp_StepNum", "14"),
        ("Cfpp_ExpPP", "-10"), ("Cfpp_Suctions", "14"), ("SampleType", "0"),
    });

    public static PushModel OptiMpp { get; } = Family("optimpp", "OptiMPP", "ASTM D5950", run => new[]
    {
        ("Pour_Result", Vary(-21, run, 3, "0")), ("Pour_ResultTime", "52"), ("Pour_StepNum", "9"), ("Pour_Tilts", "9"),
        ("PourpointResult", Vary(-21, run, 3, "0")), ("PourpointSpec", "0"), ("PourpointEndOfTest", "1"),
        ("ExpectedPourpoint", "-18"), ("CorrectedPourpoint", Vary(-21, run, 3, "0")), ("SampleType", "0"),
    });

    public static PushModel OptiMvd { get; } = Family("optimvd", "OptiMVD", "ASTM D7042", run => new[]
    {
        ("Viscosity", Vary(3.215, run, 0.004, "0.000")), ("DynamicViscosity", Vary(2.684, run, 0.003, "0.000")),
        ("Density", Vary(0.8349, run, 0.0002, "0.0000")),
    });

    // El OptiFuel manda otra forma: {"AnalyzerType":"OptiFuel","MetadataLst":{...},"DataLst":[{Label,Unit,Value}]}.
    // Se parte de un resultado real y se cambian la serie, la muestra, el operador y la hora.
    // Se trabaja sobre el texto (en Latin-1) para no tocar ningun otro byte: el mensaje real
    // trae el signo de grado en un byte que no es UTF-8 valido, y asi tiene que salir.
    public static PushModel OptiFuel { get; } = new("optifuel", "OptiFuel", SendNul: false, KeepOpen: true, BuildPayload: (device, run) =>
    {
        var json = Templates.Text("optifuel-result.json");
        json = Patch.JsonString(json, "InstrumentSN", device.Serial);
        json = Patch.JsonString(json, "InstrumentName", device.Name);
        json = Patch.JsonString(json, "SampleID", run.SampleId);
        json = Patch.JsonString(json, "Operator", run.Operator);
        json = Patch.JsonString(json, "StartTime", run.Start.ToString("yyyy-MM-dd'T'HH:mm:ss", Inv));
        // el octanaje cambia un poco de un ensayo al otro
        var ron = 89.0 + run.Number % 7 * 0.1;
        json = json.Replace("{\"Label\":\"RON\",\"Unit\":\"\",\"Value\":\"89.0\"}",
            $"{{\"Label\":\"RON\",\"Unit\":\"\",\"Value\":\"{ron.ToString("0.0", Inv)}\"}}", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(json);
    });

    public static PushModel? Find(string model) => model.ToLowerInvariant() switch
    {
        "optipmd" => OptiPmd,
        "opticpp" => OptiCpp,
        "optifzp" => OptiFzp,
        "optifpp" => OptiFpp,
        "optimpp" => OptiMpp,
        "optimvd" => OptiMvd,
        "optifuel" => OptiFuel,
        _ => null,
    };
}

// UN EQUIPO QUE ENVIA SOLO: cuando termina un ensayo le manda el resultado al programa
internal sealed class PushInstrument : IEmulatedInstrument
{
    private readonly PushModel _model;
    private readonly string _collectorHost;
    private readonly int _udpPort;
    private readonly int _timeoutMs;
    private readonly EmulatorLog _log;
    private readonly object _gate = new();
    private bool _on = true;
    private int _runs, _repeats;
    private RunInfo? _lastRun;
    private string? _lastError;

    public PushInstrument(PushModel model, string serial, string name, string collectorHost, int udpPort, EmulatorLog log, int timeoutMs = 5000)
    {
        _model = model;
        Serial = serial;
        Name = string.IsNullOrWhiteSpace(name) ? serial : name;
        _collectorHost = collectorHost;
        _udpPort = udpPort;
        _timeoutMs = timeoutMs;
        _log = log;
    }

    public string Serial { get; }
    public string Model => _model.Model;
    public string Name { get; }
    public string AnalyzerType => _model.AnalyzerType;

    public Task StartAsync() => Task.CompletedTask;

    public Task SetPowerAsync(bool on)
    {
        lock (_gate) _on = on;
        _log.Add(Serial, on ? "encendido" : "apagado");
        return Task.CompletedTask;
    }

    // el mensaje que el equipo mandaria por ese ensayo
    public byte[] BuildPayload(RunInfo run) => _model.BuildPayload(this, run);

    public Task<RunOutcome> FinishRunAsync(RunInfo run, CancellationToken ct) => SendAsync(run, repeated: false, ct);

    // manda otra vez el mensaje del ultimo ensayo: sale igual, porque se arma con los mismos datos
    public Task<RunOutcome> RepeatLastRunAsync(CancellationToken ct)
    {
        RunInfo? run;
        lock (_gate) run = _lastRun;
        return run is null
            ? Task.FromResult(new RunOutcome(false, "el equipo todavia no termino ningun ensayo"))
            : SendAsync(run, repeated: true, ct);
    }

    private async Task<RunOutcome> SendAsync(RunInfo run, bool repeated, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_on) return new RunOutcome(false, "el equipo esta apagado");
        }

        _log.Add(Serial, repeated
            ? $"REPETIDO: manda otra vez el resultado de la muestra \"{run.SampleId}\". El programa no deberia guardarlo de nuevo"
            : $"termino el ensayo de la muestra \"{run.SampleId}\": se envia al programa");
        LimsClient.Result result;
        try
        {
            result = await LimsClient.SendAsync(_collectorHost, _udpPort, BuildPayload(run), _model.SendNul, _model.KeepOpen,
                _timeoutMs, text => _log.Add(Serial, text), ct);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            result = new LimsClient.Result(8, ex.Message, string.Empty);
        }

        lock (_gate)
        {
            if (repeated) _repeats++;
            else
            {
                _runs++;
                _lastRun = run;
            }
            _lastError = result.Code == 0 ? null : result.Detail;
        }
        _log.Add(Serial, result.Code == 0 ? $"muestra \"{run.SampleId}\": {result.Detail}" : $"FALLO el envio de \"{run.SampleId}\": {result.Detail}");
        return new RunOutcome(result.Code == 0, result.Detail);
    }

    public InstrumentSnapshot Snapshot()
    {
        lock (_gate)
            return new InstrumentSnapshot(Serial, Model, Name, "envio", null, _on, 0, _runs, _lastRun?.SampleId, 0, 0, 0, 0, _lastError, Repeats: _repeats);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
