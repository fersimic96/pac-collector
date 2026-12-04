using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace PacCollector.MockDevice.Emulation;

// LOS EQUIPOS QUE MANDAN EL INFORME COMO SI EL PROGRAMA FUERA UNA IMPRESORA.
//
// Hay dos formas de imprimir:
//   - por IPP (puerto 631): OptiPMD, OptiCPP y OptiFZP. Es un pedido HTTP "POST /ipp"
//     con el informe adentro.
//   - "en crudo" (puerto 9100): el OptiDist. Abre la conexion, manda el informe y corta.
//
// Cada molde es un informe real al que se le reemplazaron la serie, la muestra, el
// operador y las fechas por marcas (@@SAMPLE:23@@, @@RUNDATE@@...). Al terminar un
// ensayo el emulador completa las marcas. El numero de una marca es el ancho del campo:
// el informe es de columnas fijas y el valor se escribe ocupando ese ancho exacto.
internal sealed record PrintModel(
    string Model,
    string AnalyzerType,
    // true = en crudo (puerto 9100). false = IPP (puerto 631).
    bool Raw,
    string Template,
    // el informe del OptiDist solo admite series de 5 digitos
    bool FiveDigitSerial = false)
{
    public static PrintModel OptiPmd { get; } = new("optipmd-print", "OptiPMD", Raw: false, Templates.Text("optipmd-print.bin"));
    public static PrintModel OptiCpp { get; } = new("opticpp-print", "OptiCPP", Raw: false, Templates.Text("opticpp-print.bin"));
    public static PrintModel OptiFzp { get; } = new("optifzp-print", "OptiFZP", Raw: false, Templates.Text("optifzp-print.bin"));
    public static PrintModel OptiDist { get; } = new("optidist-print", "OptiDist", Raw: true, Templates.Text("optidist-print.bin"), FiveDigitSerial: true);

    public static PrintModel? Find(string model) => model.ToLowerInvariant() switch
    {
        "optipmd-print" => OptiPmd,
        "opticpp-print" => OptiCpp,
        "optifzp-print" => OptiFzp,
        "optidist-print" => OptiDist,
        _ => null,
    };
}

internal sealed partial class PrintInstrument : IEmulatedInstrument
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly PrintModel _model;
    private readonly string _collectorHost;
    private readonly int _port;
    private readonly int _timeoutMs;
    private readonly EmulatorLog _log;
    private readonly object _gate = new();
    private bool _on = true;
    private int _runs, _repeats;
    private RunInfo? _lastRun;
    private string? _lastError;

    public PrintInstrument(PrintModel model, string serial, string name, string collectorHost, int port, EmulatorLog log, int timeoutMs = 5000)
    {
        if (model.FiveDigitSerial && !FiveDigits().IsMatch(serial))
            throw new ArgumentException($"el {model.AnalyzerType} por impresion necesita una serie de 5 digitos (por ejemplo 90102) y tiene \"{serial}\"");
        _model = model;
        Serial = serial;
        Name = string.IsNullOrWhiteSpace(name) ? serial : name;
        _collectorHost = collectorHost;
        _port = port;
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

    // el informe que el equipo imprimiria por ese ensayo
    public byte[] BuildJob(RunInfo run)
    {
        var text = FixedField().Replace(_model.Template, match =>
        {
            var width = int.Parse(match.Groups[2].Value, Inv);
            var value = match.Groups[1].Value switch
            {
                "SERIAL" => Serial,
                "OPERATOR" => run.Operator,
                "SAMPLE" => run.SampleId,
                _ => throw new InvalidOperationException($"marca desconocida en el molde: {match.Value}"),
            };
            // siempre quedan al menos dos espacios antes de la columna siguiente
            if (value.Length > width - 2) value = value[..(width - 2)];
            return value.PadRight(width);
        });

        var testDate = run.Start.ToString("dd/MM/yyyy HH:mm:ss", Inv);
        text = text
            .Replace("@@PRINTDATE@@", run.End.ToString("dd MMM yyyy  HH:mm", Inv), StringComparison.Ordinal)
            .Replace("@@RUNDATE@@", run.Start.ToString("dd MMM yyyy  HH:mm", Inv), StringComparison.Ordinal)
            .Replace("@@RUNDATE1@@", run.Start.ToString("dd MMM yyyy HH:mm", Inv), StringComparison.Ordinal)
            // el informe del OptiDist
            .Replace("@@SERIAL5@@", Serial, StringComparison.Ordinal)
            .Replace("@@HDATE@@", run.End.ToString("dd/MM/yyyy", Inv), StringComparison.Ordinal)
            .Replace("@@HTIME@@", run.End.ToString("HH:mm:ss", Inv), StringComparison.Ordinal)
            .Replace("@@SAMPLE@@", Shorten(run.SampleId, 30), StringComparison.Ordinal)
            .Replace("@@OPERATOR@@", Shorten(run.Operator, 30), StringComparison.Ordinal)
            // la fecha del ensayo sale en tres pedazos, como la imprime el equipo
            .Replace("@@TD1@@", testDate[..1], StringComparison.Ordinal)
            .Replace("@@TD2@@", testDate[1..2], StringComparison.Ordinal)
            .Replace("@@TDREST@@", testDate[2..], StringComparison.Ordinal);

        if (text.Contains("@@", StringComparison.Ordinal))
            throw new InvalidOperationException("quedo una marca sin completar en el informe");
        return Encoding.Latin1.GetBytes(text);
    }

    public Task<RunOutcome> FinishRunAsync(RunInfo run, CancellationToken ct) => PrintAsync(run, repeated: false, ct);

    // imprime otra vez el informe del ultimo ensayo: sale igual, porque se arma con los mismos datos
    public Task<RunOutcome> RepeatLastRunAsync(CancellationToken ct)
    {
        RunInfo? run;
        lock (_gate) run = _lastRun;
        return run is null
            ? Task.FromResult(new RunOutcome(false, "el equipo todavia no termino ningun ensayo"))
            : PrintAsync(run, repeated: true, ct);
    }

    private async Task<RunOutcome> PrintAsync(RunInfo run, bool repeated, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_on) return new RunOutcome(false, "el equipo esta apagado");
        }

        _log.Add(Serial, repeated
            ? $"REPETIDO: imprime otra vez el informe de la muestra \"{run.SampleId}\". El programa no deberia guardarlo de nuevo"
            : $"termino el ensayo de la muestra \"{run.SampleId}\": imprime el informe en el puerto {_port}");
        RunOutcome outcome;
        try
        {
            var job = BuildJob(run);
            outcome = _model.Raw
                ? await PrintClient.SendRawAsync(_collectorHost, _port, job, _timeoutMs, ct)
                : await PrintClient.SendIppAsync(_collectorHost, _port, job, _timeoutMs, ct);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            outcome = new RunOutcome(false, $"no se pudo imprimir en {_collectorHost}:{_port}: {ex.Message}");
        }

        lock (_gate)
        {
            if (repeated) _repeats++;
            else
            {
                _runs++;
                _lastRun = run;
            }
            _lastError = outcome.Ok ? null : outcome.Detail;
        }
        _log.Add(Serial, outcome.Ok ? $"muestra \"{run.SampleId}\": {outcome.Detail}" : $"FALLO la impresion de \"{run.SampleId}\": {outcome.Detail}");
        return outcome;
    }

    public InstrumentSnapshot Snapshot()
    {
        lock (_gate)
            return new InstrumentSnapshot(Serial, Model, Name, "impresion", null, _on, 0, _runs, _lastRun?.SampleId, 0, 0, 0, 0, _lastError, Repeats: _repeats);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Shorten(string value, int max) => value.Length <= max ? value : value[..max];

    [GeneratedRegex(@"@@(SERIAL|OPERATOR|SAMPLE):(\d+)@@")]
    private static partial Regex FixedField();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex FiveDigits();
}

// como manda un informe una impresora
internal static class PrintClient
{
    // IPP: un pedido HTTP "POST /ipp" con el trabajo de impresion en el cuerpo
    public static async Task<RunOutcome> SendIppAsync(string host, int port, byte[] job, int timeoutMs, CancellationToken ct = default)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await ConnectAsync(client, host, port, timeoutMs, ct);
        await using var stream = client.GetStream();

        var headers = new StringBuilder();
        headers.Append("POST /ipp HTTP/1.1\r\n");
        headers.Append($"Host: {host}:{port}\r\n");
        headers.Append("Content-Type: application/ipp\r\n");
        headers.Append($"Content-Length: {job.Length}\r\n");
        headers.Append("User-Agent: pac-mock/0.2\r\n");
        headers.Append("Connection: close\r\n");
        headers.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers.ToString()), ct);
        await stream.WriteAsync(job, ct);
        await stream.FlushAsync(ct);
        client.Client.Shutdown(SocketShutdown.Send);

        var response = await ReadToEndAsync(stream, timeoutMs, ct);
        var firstLine = Encoding.ASCII.GetString(response, 0, Math.Min(response.Length, 64)).Split('\r')[0];
        if (response.Length == 0) return new RunOutcome(false, "el programa no respondio al trabajo de impresion");
        return firstLine.Contains(" 200", StringComparison.Ordinal)
            ? new RunOutcome(true, $"informe de {job.Length} bytes recibido por el programa (IPP)")
            : new RunOutcome(false, $"el programa respondio \"{firstLine}\"");
    }

    // en crudo: se conecta, manda el informe y corta. El programa no contesta nada.
    public static async Task<RunOutcome> SendRawAsync(string host, int port, byte[] job, int timeoutMs, CancellationToken ct = default)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await ConnectAsync(client, host, port, timeoutMs, ct);
        await using var stream = client.GetStream();
        await stream.WriteAsync(job, ct);
        await stream.FlushAsync(ct);
        client.Client.Shutdown(SocketShutdown.Send);
        // se espera a que el programa cierre su lado: ahi ya leyo todo
        await ReadToEndAsync(stream, timeoutMs, ct);
        return new RunOutcome(true, $"informe de {job.Length} bytes enviado al programa (en crudo)");
    }

    private static async Task ConnectAsync(TcpClient client, string host, int port, int timeoutMs, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            await client.ConnectAsync(host, port, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"no hubo respuesta al conectar en {timeoutMs} ms");
        }
    }

    private static async Task<byte[]> ReadToEndAsync(NetworkStream stream, int timeoutMs, CancellationToken ct)
    {
        var response = new MemoryStream();
        var buffer = new byte[4096];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer, timeout.Token);
                if (read == 0) break;
                response.Write(buffer, 0, read);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* se evalua lo que haya llegado */ }
        catch (IOException) { /* el programa corto */ }
        return response.ToArray();
    }
}
