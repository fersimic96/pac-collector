using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using PacCollector.Application.Services;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Tests.Network;

// LOS EQUIPOS QUE NO DAN EL RESULTADO POR ENTREGADO (el OptiFlash).
//
// El OptiDist deja de avisar "tengo un resultado" cuando se lo piden. El OptiFlash no:
// sigue ofreciendo el mismo hasta que se le confirma con "Set ResultAck". En la prueba
// del 3/12/2026 el programa pidio 1.257 veces el mismo resultado.
//
// Aca se prueban las dos reglas del conector:
//   1. no repetir el pedido mientras el aviso del equipo no cambie
//   2. confirmar el resultado guardado, si el equipo tiene encendida esa opcion
// contra un equipo simulado que se comporta como el OptiFlash.
public class PollResultAckTests
{
    private const string Serial = "77";

    // un equipo cualquiera que necesita confirmacion, descrito con una ficha
    private static readonly IPollProtocol Protocol = new ConfigurablePollProtocol(PollSpecLoader.Parse("""
        {
          "pluginId": "optix-poll", "displayName": "Equipo X", "analyzerType": "OptiX",
          "primaryKeys": ["Valor"],
          "poll": {
            "rootTag": "OptiX",
            "resultAck": true,
            "status": { "serialField": "sn", "resultMarkerFields": ["muestra", "fin"] },
            "result": { "serialField": "sn", "sampleIdField": "muestra", "values": [ { "key": "Valor", "field": "lValor", "divideBy": 100 } ] }
          }
        }
        """, "prueba"));

    // ── regla 1: no repetir el pedido ────────────────────────────────────────

    [Fact]
    public async Task WithoutConfirmation_TheSameResultIsAskedForOnce()
    {
        // el equipo ofrece siempre la muestra A, como el OptiFlash con "yt24 c"
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store();

        await RunAsync(device, ack: false, store, until: () => device.Count(Protocol.StatusRequest) >= 8);

        device.Count(Protocol.ResultRequest).Should().Be(1, "es el resultado que ya se pidio: no se vuelve a pedir");
        device.Count(Protocol.AckRequest!).Should().Be(0, "la confirmacion esta apagada");
        store.Saved.Should().Equal("A");
    }

    [Fact]
    public async Task WithoutConfirmation_WhenTheNoticeChanges_TheResultIsAskedForAgain()
    {
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store();

        await RunAsync(device, ack: false, store, until: () =>
        {
            // despues de unas consultas el equipo termina otro ensayo: cambia la hora de fin
            if (device.Count(Protocol.StatusRequest) >= 4) device.EndTime = 200;
            return device.Count(Protocol.ResultRequest) >= 2 && device.Count(Protocol.StatusRequest) >= 8;
        });

        device.Count(Protocol.ResultRequest).Should().Be(2, "se pide una vez por cada aviso distinto");
    }

    [Fact]
    public async Task WithoutConfirmation_TheResultIsCheckedAgainAfterAWhile()
    {
        // por las dudas: si el equipo cambia de resultado sin cambiar su aviso, igual llega
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store();

        await RunAsync(device, ack: false, store, recheckMs: 500, until: () => device.Count(Protocol.ResultRequest) >= 2);

        device.Count(Protocol.ResultRequest).Should().BeGreaterThanOrEqualTo(2);
        store.Saved.Should().Equal(new[] { "A" }, "la segunda vez es la misma: no se guarda de nuevo");
    }

    [Fact]
    public async Task AResultThatCouldNotBeProcessed_IsNotAskedForOverAndOver()
    {
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store { Fails = true };

        await RunAsync(device, ack: true, store, until: () => device.Count(Protocol.StatusRequest) >= 8);

        device.Count(Protocol.ResultRequest).Should().Be(1);
        device.Count(Protocol.AckRequest!).Should().Be(0, "no quedo guardado: no se confirma");
    }

    // ── regla 2: confirmar ──────────────────────────────────────────────────

    [Fact]
    public async Task WithConfirmation_TheResultIsConfirmedAfterSavingIt_AndTheDeviceStopsOfferingIt()
    {
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store();

        await RunAsync(device, ack: true, store, until: () => device.Waiting == 0 && device.StatusesAfterLastAck >= 3);

        var requests = device.Requests.ToArray();
        var result = Array.IndexOf(requests, Protocol.ResultRequest);
        requests[result + 1].Should().Be(Protocol.AckRequest, "la confirmacion va justo despues de guardar el resultado");
        device.Count(Protocol.ResultRequest).Should().Be(1);
        device.Count(Protocol.AckRequest!).Should().Be(1);
        store.Saved.Should().Equal("A");
        requests.Should().OnlyContain(r => r == Protocol.StatusRequest || r == Protocol.ResultRequest || r == Protocol.AckRequest,
            "al equipo no se le manda ninguna otra cosa");
    }

    [Fact]
    public async Task WithConfirmation_EveryWaitingResultArrives_OneAfterTheOther()
    {
        // el equipo tiene tres ensayos sin entregar: da el siguiente recien cuando se le confirma el anterior
        await using var device = new FakeDevice("OptiX", "A", "B", "C");
        var store = new Store();

        await RunAsync(device, ack: true, store, until: () => device.Waiting == 0 && device.StatusesAfterLastAck >= 2);

        store.Saved.Should().Equal("A", "B", "C");
        device.Count(Protocol.AckRequest!).Should().Be(3);
        device.Count(Protocol.ResultRequest).Should().Be(3);
    }

    [Fact]
    public async Task WithConfirmation_AResultThatWasAlreadyStored_IsConfirmedToo_SoTheNextOneArrives()
    {
        // es lo que pasa al encender la opcion: el primero que ofrece el equipo ya estaba guardado
        await using var device = new FakeDevice("OptiX", "A", "B");
        var store = new Store();
        store.Saved.Add("A");

        await RunAsync(device, ack: true, store, until: () => device.Waiting == 0 && device.StatusesAfterLastAck >= 2);

        store.Saved.Should().Equal("A", "B");
        device.Count(Protocol.AckRequest!).Should().Be(2);
    }

    [Fact]
    public async Task WithConfirmation_IfTheDeviceKeepsOfferingTheSameResult_ItDoesNotInsist()
    {
        // un equipo que no hace caso de la confirmacion
        await using var device = new FakeDevice("OptiX", "A") { IgnoresAck = true };
        var store = new Store();

        await RunAsync(device, ack: true, store, until: () => device.StatusesAfterLastAck >= 6);

        device.Count(Protocol.ResultRequest).Should().Be(2, "se pide, se confirma, y al volver igual se confirma una vez mas y se deja");
        device.Count(Protocol.AckRequest!).Should().Be(2);
        store.Saved.Should().Equal("A");
    }

    [Fact]
    public async Task WithConfirmation_AResultThatWasNotStored_IsNotConfirmed()
    {
        // por ejemplo, de un equipo deshabilitado: confirmarlo seria perderlo
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store { Refuses = true };

        await RunAsync(device, ack: true, store, until: () => device.Count(Protocol.StatusRequest) >= 8);

        device.Count(Protocol.AckRequest!).Should().Be(0);
        device.Count(Protocol.ResultRequest).Should().Be(1);
    }

    [Fact]
    public async Task WithReadingOff_NothingIsAskedNorConfirmed()
    {
        await using var device = new FakeDevice("OptiX", "A");
        var store = new Store();

        await RunAsync(device, ack: true, store, readResults: false, until: () => device.Count(Protocol.StatusRequest) >= 5);

        device.Requests.Should().OnlyContain(r => r == Protocol.StatusRequest);
    }

    [Fact]
    public async Task IfTheDeviceDoesNotAnswerTheConfirmation_ItReconnects_AndDoesNotAskForTheSameResultAgain()
    {
        await using var device = new FakeDevice("OptiX", "A") { SilentOnAck = true };
        var store = new Store();
        var state = new PollDeviceState(Serial, "127.0.0.1", null);

        await RunAsync(device, ack: true, store, state: state, receiveTimeoutMs: 500,
            until: () => device.Connections >= 2 && device.StatusesAfterLastAck >= 3);

        device.Count(Protocol.AckRequest!).Should().Be(1);
        device.Count(Protocol.ResultRequest).Should().Be(1, "al reconectar el equipo ofrece lo mismo: no se vuelve a pedir");
        store.Saved.Should().Equal("A");
    }

    // ── un equipo que no necesita confirmacion ───────────────────────────────

    [Fact]
    public async Task TheOptiDist_IsNeverSentAConfirmation_EvenWithTheOptionOn()
    {
        var optidist = PollProtocols.Builtin.Single(p => p.AnalyzerType == "OptiDist");
        optidist.AckRequest.Should().BeNull("el OptiDist da el resultado por entregado cuando se lo piden");

        var status = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optidist-status.xml"));
        var result = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optidist-result.xml"));
        await using var device = new FakeDevice("OptiDist", "A") { RawStatus = status, RawResult = result };
        var store = new Store();

        await RunAsync(device, ack: true, store, protocol: optidist, serial: "15003",
            until: () => device.Count(optidist.StatusRequest) >= 6);

        device.Requests.Should().OnlyContain(r => r == optidist.StatusRequest || r == optidist.ResultRequest);
        device.Requests.Should().NotContain(r => r.Contains("<command>Set</command>"));
    }

    // ── el OptiFlash, con sus mensajes reales ────────────────────────────────

    [Fact]
    public async Task TheOptiFlash_WithItsRealMessages_IsConfirmedWithSetResultAck()
    {
        var optiflash = PollProtocols.Builtin.Single(p => p.AnalyzerType == "OptiFlash");
        var status = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optiflash-status.xml"));
        var result = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optiflash-result.xml"));
        await using var device = new FakeDevice("OptiFlash", "yt24 c")
        {
            RawStatus = status,
            RawResult = result,
            // ulNewData 483 tiene encendido el primer bit ("hay resultado"); 482 no
            RawStatusWithoutResult = status.Replace("<ulNewData>483</ulNewData>", "<ulNewData>482</ulNewData>"),
        };
        var store = new Store();

        await RunAsync(device, ack: true, store, protocol: optiflash, serial: "100164",
            until: () => device.Waiting == 0 && device.StatusesAfterLastAck >= 2);

        device.Requests.Should().Contain(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiFlash version=\"1\"><Request><command>Set</command><argument>ResultAck</argument></Request></OptiFlash>");
        device.Count(optiflash.AckRequest!).Should().Be(1);
        device.Count(optiflash.ResultRequest).Should().Be(1);
    }

    // ── ayudas ───────────────────────────────────────────────────────────────

    // lo que el programa haria con cada resultado: guardarlo la primera vez
    private sealed class Store
    {
        public List<string> Saved { get; } = new();
        public bool Fails { get; init; }       // el resultado no se puede procesar
        public bool Refuses { get; init; }     // se procesa pero no queda ninguna muestra

        public Task<ProcessOutcome> Receive(string resultXml)
        {
            if (Fails) throw new InvalidDataException("resultado ilegible");
            if (Refuses) return Task.FromResult(ProcessOutcome.NotStored);
            lock (Saved)
            {
                if (Saved.Contains(resultXml)) return Task.FromResult(ProcessOutcome.AlreadyStored);
                Saved.Add(resultXml);
                return Task.FromResult(ProcessOutcome.Saved);
            }
        }
    }

    // corre la consulta contra el equipo simulado hasta que se cumpla la condicion
    private static async Task RunAsync(
        FakeDevice device, bool ack, Store store, Func<bool> until,
        bool readResults = true, int recheckMs = 60_000, int receiveTimeoutMs = 3000,
        IPollProtocol? protocol = null, string serial = Serial, PollDeviceState? state = null)
    {
        protocol ??= Protocol;
        state ??= new PollDeviceState(serial, "127.0.0.1", null);
        var poller = new DevicePoller(
            protocol,
            new PollDevice(serial, "127.0.0.1", device.Port, readResults, IntervalMs: 200, AckResults: ack),
            connectTimeoutMs: 2000, receiveTimeoutMs: receiveTimeoutMs, reconnectDelayMs: 200,
            onResult: (xml, _, _) => store.Receive(device.SampleOf(xml)),
            state, sameResultRecheckMs: recheckMs);

        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => poller.RunAsync(cts.Token));
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!until())
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("la condicion no se cumplio. Pedidos: "
                        + string.Join(" / ", device.Requests.Select(FakeDevice.Short)) + " · error: " + state.Snapshot().LastError);
                await Task.Delay(20);
            }
        }
        finally
        {
            cts.Cancel();
            await run;
        }
    }

    // EQUIPO SIMULADO que se comporta como el OptiFlash: tiene una fila de resultados sin
    // entregar, avisa mientras la fila no este vacia, entrega siempre el primero y pasa
    // al siguiente recien cuando le llega "Set ResultAck".
    private sealed class FakeDevice : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptTask;
        private readonly string _root;
        private readonly Queue<string> _waiting;
        private readonly object _gate = new();
        private int _statusesAfterLastAck;
        private bool _ackSeen;
        private int _connections;

        public FakeDevice(string rootTag, params string[] waitingSamples)
        {
            _root = rootTag;
            _waiting = new Queue<string>(waitingSamples);
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptTask = Task.Run(AcceptLoopAsync);
        }

        public int Port { get; }
        public ConcurrentQueue<string> Requests { get; } = new();

        // la hora de fin que muestra el estado: cambia cuando el equipo termina otro ensayo
        public volatile int EndTime = 100;
        public bool IgnoresAck { get; init; }      // contesta la confirmacion pero sigue ofreciendo lo mismo
        public bool SilentOnAck { get; init; }     // no contesta la confirmacion
        // mensajes reales para usar en lugar de los armados
        public string? RawStatus { get; init; }
        public string? RawStatusWithoutResult { get; init; }
        public string? RawResult { get; init; }

        public int Waiting { get { lock (_gate) return _waiting.Count; } }
        public int Connections => Volatile.Read(ref _connections);
        // consultas de estado desde la ultima confirmacion: para esperar a ver que el programa no hace nada mas
        public int StatusesAfterLastAck { get { lock (_gate) return _ackSeen ? _statusesAfterLastAck : 0; } }

        public int Count(string request) => Requests.Count(r => r == request);

        // el resultado se identifica por su muestra (los mensajes reales traen siempre la misma)
        public string SampleOf(string resultXml)
        {
            var open = resultXml.IndexOf("<muestra>", StringComparison.Ordinal);
            return open < 0 ? resultXml : resultXml[(open + 9)..resultXml.IndexOf("</muestra>", StringComparison.Ordinal)];
        }

        public static string Short(string request)
            => request.Contains("PollStatus") ? "estado" : request.Contains("ResultAck") ? "CONFIRMA" : request.Contains("Result") ? "resultado" : request;

        private string? Answer(string request)
        {
            lock (_gate)
            {
                if (request.Contains("<argument>PollStatus</argument>"))
                {
                    if (_ackSeen) _statusesAfterLastAck++;
                    var has = _waiting.Count > 0;
                    if (RawStatus is not null) return has ? RawStatus : RawStatusWithoutResult ?? RawStatus;
                    return $"<?xml version=\"1.0\"?><{_root} version=\"1\"><PollStatus><sn>{Serial}</sn><ulNewData>{(has ? 1 : 0)}</ulNewData>"
                        + $"<muestra>en pantalla</muestra><fin>{EndTime}</fin></PollStatus></{_root}>";
                }
                if (request.Contains("<command>Get</command><argument>Result</argument>"))
                {
                    if (RawResult is not null) return RawResult;
                    var sample = _waiting.Count > 0 ? _waiting.Peek() : "ninguna";
                    return $"<?xml version=\"1.0\"?><{_root} version=\"1\"><Result><sn>{Serial}</sn><muestra>{sample}</muestra><lValor>5700</lValor></Result></{_root}>";
                }
                if (request.Contains("<command>Set</command><argument>ResultAck</argument>"))
                {
                    _ackSeen = true;
                    _statusesAfterLastAck = 0;
                    if (SilentOnAck) return null;
                    if (!IgnoresAck && _waiting.Count > 0) _waiting.Dequeue();
                    return $"<?xml version=\"1.0\"?><{_root} version=\"1\"><Response><command>Set</command><argument>ResultAck</argument></Response></{_root}>";
                }
                return $"<?xml version=\"1.0\"?><{_root} version=\"1\"><Error/></{_root}>";
            }
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    Interlocked.Increment(ref _connections);
                    await using var stream = client.GetStream();
                    while (!_cts.IsCancellationRequested)
                    {
                        var request = await ReadXmlAsync(stream, _cts.Token);
                        if (request is null) break;
                        Requests.Enqueue(request);
                        var answer = Answer(request);
                        if (answer is null) continue;      // no contesta: el programa va a cortar por tiempo
                        var bytes = Encoding.UTF8.GetBytes(answer);
                        await stream.WriteAsync(bytes, _cts.Token);
                        await stream.FlushAsync(_cts.Token);
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (IOException) { }
                catch (SocketException) { }
            }
        }

        private async Task<string?> ReadXmlAsync(NetworkStream stream, CancellationToken ct)
        {
            var buffer = new byte[4096];
            var text = new StringBuilder();
            var close = $"</{_root}>";
            while (true)
            {
                var read = await stream.ReadAsync(buffer, ct);
                if (read == 0) return null;
                text.Append(Encoding.UTF8.GetString(buffer, 0, read));
                var current = text.ToString();
                if (current.Contains(close, StringComparison.Ordinal)) return current;
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _acceptTask; } catch { /* ya se detuvo */ }
            _cts.Dispose();
        }
    }
}
