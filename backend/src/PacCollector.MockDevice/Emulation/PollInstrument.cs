using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PacCollector.MockDevice.Emulation;

// COMO SE COMPORTA CADA TIPO DE EQUIPO POR CONSULTA.
//
// Los dos hablan igual: una conexion TCP, un pedido en XML y una respuesta en XML,
// envueltos en una etiqueta con el nombre del equipo. Lo que cambia:
//
//   OptiDist   Da el resultado por entregado cuando se lo piden ("Get Result"): deja
//              de avisar que tiene uno.
//   OptiFlash  NO lo da por entregado: lo sigue ofreciendo hasta que le llega la
//              confirmacion ("Set ResultAck"). Recien ahi pasa al siguiente.
internal sealed record PollModel(
    string Model,
    string AnalyzerType,
    string RootTag,
    // true: el resultado sigue en espera hasta que llega "Set ResultAck"
    bool NeedsAck,
    // Que muestra el estado cuando hay mas de un resultado en espera:
    //   true  la muestra del resultado que va a entregar (el mas viejo)
    //   false la muestra del ultimo ensayo, aunque entregue uno anterior. Asi se vio en el
    //         OptiFlash real: el estado mostraba un ensayo y "Get Result" entregaba otro.
    bool StatusShowsNextResult,
    string StatusTemplate,
    string ResultTemplate,
    // arma la respuesta de estado: (molde, equipo, ultimo ensayo o null, hay resultado en espera)
    Func<string, PollInstrument, RunInfo?, bool, string> BuildStatus,
    // arma el resultado de un ensayo: (molde, equipo, ensayo)
    Func<string, PollInstrument, RunInfo, string> BuildResult)
{
    public static PollModel OptiDist { get; } = new(
        "optidist", "OptiDist", "OptiDist", NeedsAck: false, StatusShowsNextResult: true,
        Templates.Text("optidist-status.xml"), Templates.Text("optidist-result.xml"),
        BuildStatus: (template, device, last, pending) =>
        {
            var xml = Patch.Tag(template, "achSerialNumber", device.Serial);
            xml = Patch.Tag(xml, "achInstrumentName", device.Name);
            xml = Patch.Tag(xml, "achSampleNo", last?.SampleId ?? string.Empty);
            xml = Patch.Tag(xml, "achOperator", last?.Operator ?? string.Empty);
            // el primer bit de ulNewData avisa "hay un resultado sin leer"
            return Patch.Tag(xml, "ulNewData", pending ? "1" : "0");
        },
        BuildResult: (template, device, run) =>
        {
            var xml = Patch.Tag(template, "chSerialNumber", device.Serial);
            xml = Patch.Tag(xml, "chInstrumentName", device.Name);
            xml = Patch.Tag(xml, "chSampleNo", run.SampleId);
            xml = Patch.Tag(xml, "chOperator", run.Operator);
            xml = Patch.Tag(xml, "chNotes", $"Ensayo {run.Number} del emulador");
            xml = Patch.Tag(xml, "tTimeAtStart", Patch.DeviceSeconds(run.Start).ToString());
            return Patch.Tag(xml, "tTimeAtEnd", Patch.DeviceSeconds(run.End).ToString());
        });

    public static PollModel OptiFlash { get; } = new(
        "optiflash", "OptiFlash", "OptiFlash", NeedsAck: true, StatusShowsNextResult: false,
        Templates.Text("optiflash-status.xml"), Templates.Text("optiflash-result.xml"),
        BuildStatus: (template, device, last, pending) =>
        {
            var xml = Patch.Tag(template, "achInstrumentSN", device.Serial);
            xml = Patch.Tag(xml, "achInstrumentName", device.Name);
            xml = Patch.Tag(xml, "achSampleID", last?.SampleId ?? string.Empty);
            xml = Patch.Tag(xml, "achOperator", last?.Operator ?? string.Empty);
            if (last is not null)
            {
                xml = Patch.Tag(xml, "tTimeAtStart", Patch.DeviceSeconds(last.Start).ToString());
                xml = Patch.Tag(xml, "tTimeAtEnd", Patch.DeviceSeconds(last.End).ToString());
            }
            // En el equipo real ulNewData vale 483 con un resultado sin confirmar. El primer
            // bit es el del resultado: sin resultado queda en 482.
            return Patch.Tag(xml, "ulNewData", pending ? "483" : "482");
        },
        BuildResult: (template, device, run) =>
        {
            var xml = Patch.Tag(template, "m_achInstrumentSN", device.Serial);
            xml = Patch.Tag(xml, "achInstrumentName", device.Name);
            xml = Patch.Tag(xml, "achSampleID", run.SampleId);
            xml = Patch.Tag(xml, "achOperator", run.Operator);
            xml = Patch.Tag(xml, "achFile", $"r{run.Number:D7}");
            xml = Patch.Tag(xml, "tTimeAtStart", Patch.DeviceSeconds(run.Start).ToString());
            xml = Patch.Tag(xml, "tTimeAtEnd", Patch.DeviceSeconds(run.End).ToString());
            // el punto de inflamacion cambia un poco de un ensayo al otro (en milesimas de grado)
            var measured = 55000 + run.Number % 10 * 500;
            xml = Patch.Tag(xml, "lFlashPoint", measured.ToString());
            return Patch.Tag(xml, "lCorrectedFlashPoint", (measured + 3000).ToString());
        });

    public static PollModel? Find(string model) => model.ToLowerInvariant() switch
    {
        "optidist" => OptiDist,
        "optiflash" => OptiFlash,
        _ => null,
    };
}

// UN EQUIPO POR CONSULTA EMULADO: atiende un puerto TCP y contesta lo que PAC Collector
// le pide, igual que el equipo real.
//
//   "Get PollStatus"  contesta el estado. Avisa si tiene un resultado en espera.
//   "Get Result"      entrega el resultado mas viejo que tiene en espera.
//   "Set ResultAck"   (solo el OptiFlash) da por entregado ese resultado y pasa al siguiente.
//   cualquier otra cosa: no contesta, y lo cuenta como pedido desconocido.
//
// Lleva la cuenta de cada pedido que recibe, para poder comprobar que el programa no
// pide de mas (un resultado se pide una vez) ni manda nada que no deba.
internal sealed class PollInstrument : IEmulatedInstrument
{
    private readonly PollModel _model;
    private readonly IPAddress _bind;
    private readonly EmulatorLog _log;
    private readonly object _gate = new();
    private readonly Queue<(RunInfo Run, string Xml)> _waiting = new();
    private readonly List<TcpClient> _clients = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private RunInfo? _lastRun;
    private string? _lastRunXml;
    private string? _lastDelivered;
    private int _runs, _repeats, _status, _result, _ack, _unknown;
    private string? _lastError;

    public PollInstrument(PollModel model, string serial, string name, int port, IPAddress bind, EmulatorLog log)
    {
        _model = model;
        Serial = serial;
        Name = string.IsNullOrWhiteSpace(name) ? serial : name;
        Port = port;
        _bind = bind;
        _log = log;
    }

    public string Serial { get; }
    public string Model => _model.Model;
    public string Name { get; }
    public string AnalyzerType => _model.AnalyzerType;
    public bool NeedsAck => _model.NeedsAck;

    // el puerto donde atiende. Con 0 al crear, queda el que asigne el sistema.
    public int Port { get; private set; }

    // PARA PROBAR FALLAS. El equipo real no hace esto.
    // contesta la confirmacion pero sigue ofreciendo el mismo resultado
    public bool IgnoresAck { get; set; }
    // no contesta la confirmacion
    public bool SilentOnAck { get; set; }

    public bool PoweredOn { get { lock (_gate) return _listener is not null; } }

    public Task StartAsync() => SetPowerAsync(true);

    public async Task SetPowerAsync(bool on)
    {
        if (on)
        {
            lock (_gate)
            {
                if (_listener is not null) return;
                try
                {
                    var listener = new TcpListener(_bind, Port);
                    listener.Start();
                    Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    _listener = listener;
                    _cts = new CancellationTokenSource();
                    _lastError = null;
                    _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
                }
                catch (SocketException ex)
                {
                    _lastError = $"no se pudo abrir el puerto {Port}: {ex.Message}";
                    _log.Add(Serial, _lastError);
                    return;
                }
            }
            _log.Add(Serial, $"encendido. Atiende en el puerto {Port}");
            return;
        }

        Task? accept;
        lock (_gate)
        {
            if (_listener is null) return;
            _cts!.Cancel();
            _listener.Stop();
            _listener = null;
            foreach (var client in _clients) client.Close();
            _clients.Clear();
            accept = _acceptTask;
            _acceptTask = null;
        }
        if (accept is not null)
        {
            try { await accept; } catch { /* ya se detuvo */ }
        }
        _log.Add(Serial, "apagado");
    }

    // el equipo termina un ensayo: el resultado queda en espera hasta que el programa lo retire
    public Task<RunOutcome> FinishRunAsync(RunInfo run, CancellationToken ct)
    {
        var xml = _model.BuildResult(_model.ResultTemplate, this, run);
        int waiting;
        lock (_gate)
        {
            _waiting.Enqueue((run, xml));
            _lastRun = run;
            _lastRunXml = xml;
            _runs++;
            waiting = _waiting.Count;
        }
        _log.Add(Serial, $"termino el ensayo de la muestra \"{run.SampleId}\". Resultados en espera: {waiting}");
        return Task.FromResult(new RunOutcome(true, $"resultado en espera ({waiting})"));
    }

    // El equipo vuelve a ofrecer el resultado de su ultimo ensayo, el mismo XML.
    // Solo se puede cuando no le queda nada en espera: si el programa todavia no retiro el
    // anterior, el aviso del equipo no cambia y el programa no lo vuelve a pedir (es la regla
    // de no repetir pedidos), asi que el repetido no se veria.
    public Task<RunOutcome> RepeatLastRunAsync(CancellationToken ct)
    {
        RunInfo run;
        lock (_gate)
        {
            if (_lastRun is null || _lastRunXml is null)
                return Task.FromResult(new RunOutcome(false, "el equipo todavia no termino ningun ensayo"));
            if (_waiting.Count > 0)
                return Task.FromResult(new RunOutcome(false,
                    "el equipo todavia tiene un resultado en espera: hay que esperar a que el programa lo retire"));
            run = _lastRun;
            _waiting.Enqueue((run, _lastRunXml));
            _repeats++;
        }
        _log.Add(Serial, $"REPETIDO: ofrece otra vez el resultado de la muestra \"{run.SampleId}\". El programa no deberia guardarlo de nuevo");
        return Task.FromResult(new RunOutcome(true, "resultado repetido en espera"));
    }

    public InstrumentSnapshot Snapshot()
    {
        lock (_gate)
            return new InstrumentSnapshot(Serial, Model, Name, "consulta", Port, _listener is not null, _waiting.Count, _runs,
                _lastRun?.SampleId, _status, _result, _ack, _unknown, _lastError, _model.NeedsAck, IgnoresAck, SilentOnAck, _repeats);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { return; }

            lock (_gate) _clients.Add(client);
            _log.Add(Serial, $"el programa se conecto desde {client.Client.RemoteEndPoint}");
            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            await using var stream = client.GetStream();
            while (!ct.IsCancellationRequested)
            {
                var request = await ReadRequestAsync(stream, ct);
                if (request is null) break;

                var answer = Answer(request);
                if (answer is null) continue;      // el equipo no contesta ese pedido

                // Latin-1: los bytes del mensaje real salen tal cual estaban
                var bytes = Encoding.Latin1.GetBytes(answer);
                await stream.WriteAsync(bytes, ct);
                await stream.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (SocketException) { }
        finally
        {
            lock (_gate) _clients.Remove(client);
            client.Dispose();
            if (!ct.IsCancellationRequested) _log.Add(Serial, "el programa se desconecto");
        }
    }

    // que contesta el equipo a cada pedido. null = no contesta.
    private string? Answer(string request)
    {
        var root = _model.RootTag;
        if (!request.Contains($"<{root} ", StringComparison.Ordinal))
        {
            lock (_gate) _unknown++;
            _log.Add(Serial, $"llego un mensaje que no es para un {root}: no se contesta");
            return null;
        }

        if (request.Contains("<command>Get</command><argument>PollStatus</argument>", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                _status++;
                var shown = _model.StatusShowsNextResult && _waiting.Count > 0 ? _waiting.Peek().Run : _lastRun;
                return _model.BuildStatus(_model.StatusTemplate, this, shown, _waiting.Count > 0);
            }
        }

        if (request.Contains("<command>Get</command><argument>Result</argument>", StringComparison.Ordinal))
        {
            string xml;
            string sample;
            bool delivered;
            lock (_gate)
            {
                _result++;
                if (_waiting.Count > 0)
                {
                    var head = _waiting.Peek();
                    xml = head.Xml;
                    sample = head.Run.SampleId;
                    // el OptiDist lo da por entregado ahora; el OptiFlash espera la confirmacion
                    delivered = !_model.NeedsAck;
                    if (delivered) _waiting.Dequeue();
                    _lastDelivered = xml;
                }
                else
                {
                    // sin nada en espera el equipo entrega el ultimo resultado que tiene
                    xml = _lastDelivered ?? _model.ResultTemplate;
                    sample = "(el ultimo que ya entrego)";
                    delivered = false;
                }
            }
            _log.Add(Serial, $"el programa pidio el resultado: se entrega la muestra \"{sample}\""
                + (_model.NeedsAck ? ". Sigue en espera hasta que lo confirme" : string.Empty));
            return xml;
        }

        if (_model.NeedsAck && request.Contains("<command>Set</command><argument>ResultAck</argument>", StringComparison.Ordinal))
        {
            string? sample = null;
            int left;
            lock (_gate)
            {
                _ack++;
                if (!IgnoresAck && !SilentOnAck && _waiting.Count > 0) sample = _waiting.Dequeue().Run.SampleId;
                left = _waiting.Count;
            }
            if (SilentOnAck)
            {
                _log.Add(Serial, "llego la confirmacion (Set ResultAck). Falla simulada: no se contesta");
                return null;
            }
            _log.Add(Serial, sample is null
                ? $"llego la confirmacion (Set ResultAck), pero no habia nada que confirmar. En espera: {left}"
                : $"el programa confirmo la muestra \"{sample}\" (Set ResultAck). En espera: {left}");
            return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<{root} version=\"1\">\n\t<Response>\n\t\t<command>Set</command>\n\t\t<argument>ResultAck</argument>\n\t</Response>\n</{root}>\n";
        }

        lock (_gate) _unknown++;
        _log.Add(Serial, $"PEDIDO DESCONOCIDO, no se contesta: {Shorten(request)}");
        return null;
    }

    private async Task<string?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var close = $"</{_model.RootTag}>";
        var buffer = new byte[4096];
        var text = new StringBuilder();
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0) return null;
            text.Append(Encoding.Latin1.GetString(buffer, 0, read));
            var current = text.ToString();
            // un pedido termina con el cierre de la etiqueta del equipo; uno que no es
            // para este equipo termina con cualquier cierre de etiqueta raiz
            if (current.Contains(close, StringComparison.Ordinal)) return current;
            if (current.Length > 64 * 1024) return current;
            if (current.TrimEnd().EndsWith('>') && current.Contains("</Request>", StringComparison.Ordinal)
                && System.Text.RegularExpressions.Regex.IsMatch(current, @"</\w+>\s*$")
                && !current.TrimEnd().EndsWith("</Request>", StringComparison.Ordinal))
                return current;
        }
    }

    private static string Shorten(string request)
    {
        var flat = request.Replace("\r", " ").Replace("\n", " ").Trim();
        return flat.Length <= 200 ? flat : flat[..200] + "...";
    }

    public async ValueTask DisposeAsync()
    {
        await SetPowerAsync(false);
        _cts?.Dispose();
    }
}
