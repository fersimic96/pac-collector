using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Tests.Network;

// el conector por consulta contra un equipo simulado en esta misma maquina
public class PollConnectorTests
{
    private const string Serial = "15003";   // el numero de serie de los ejemplos

    private static string Fixture(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string WithNewData(string xml, ulong value)
        => System.Text.RegularExpressions.Regex.Replace(xml, "<ulNewData>[^<]*</ulNewData>", $"<ulNewData>{value}</ulNewData>");

    private sealed class FixedConfig : IConfigStore
    {
        private readonly AppConfig _config = new();
        public FixedConfig()
        {
            _config.General.PollReconnectDelayMs = 200;
            _config.General.PollReceiveTimeoutMs = 3000;
            _config.General.PollConnectTimeoutMs = 2000;
        }
        public event EventHandler<AppConfig>? Changed { add { } remove { } }
        public AppConfig Snapshot() => _config.Clone();
        public void Replace(AppConfig newConfig) => throw new NotSupportedException();
        public AppConfig Update(Action<AppConfig> change) => throw new NotSupportedException();
    }

    private readonly IRawMessageStore _raw = Substitute.For<IRawMessageStore>();
    private readonly ISampleRepository _samples = Substitute.For<ISampleRepository>();
    private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();

    private static Instrument Device(int port, bool readResults, string serial = Serial, string type = "OptiDist",
        string? ip = "127.0.0.1", bool enabled = true)
        => new(AnalyzerSerial.Create(serial), type, ip, null, DateTimeOffset.UtcNow, DateTimeOffset.UnixEpoch, null, 0, enabled)
        {
            Connection = InstrumentConnection.Poll,
            PollPort = port,
            PollIntervalMs = 200,
            PollReadResults = readResults,
        };

    private PollConnector NewConnector(params Instrument[] catalog)
    {
        _instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(catalog);
        foreach (var i in catalog)
            _instruments.FindBySerialAsync(i.Serial.AsString, Arg.Any<CancellationToken>()).Returns(i);

        var plugins = Substitute.For<IPluginRegistry>();
        plugins.FindForType("OptiDist").Returns(new OptiDistResultInterpreter());
        var processing = new SampleProcessingService(
            plugins, _samples, _instruments, _raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        return new PollConnector(new FixedConfig(), _instruments, new ReceivePollResultUseCase(processing));
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(40);
    }

    [Fact]
    public void OnlyTheTwoReadRequestsExist()
    {
        // lo unico que este conector le puede mandar a un equipo
        OptiDistProtocol.PollStatusRequest.Should().Contain("<command>Get</command><argument>PollStatus</argument>");
        OptiDistProtocol.ResultRequest.Should().Contain("<command>Get</command><argument>Result</argument>");

        var requests = typeof(OptiDistProtocol)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && ((string)f.GetRawConstantValue()!).Contains("<Request>"))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        requests.Should().HaveCount(2);
        requests.Should().OnlyContain(r => r.Contains("<command>Get</command>"), "no hay ningun pedido que modifique el equipo");
    }

    [Fact]
    public async Task WithReadResultsOff_OnlyAsksForStatus_EvenIfThereIsANewResult()
    {
        var status = WithNewData(Fixture("optidist-status.xml"), 1);
        await using var server = new FakeOptiDistServer((_, _) => status);
        var connector = NewConnector(Device(server.Port, readResults: false));

        connector.Start();
        try
        {
            await WaitUntil(() => server.Requests.Count >= 3);

            server.Requests.Should().OnlyContain(r => r == OptiDistProtocol.PollStatusRequest);
            var device = connector.Devices.Single();
            device.Connected.Should().BeTrue();
            device.PendingResult.Should().BeTrue();
            await _samples.DidNotReceiveWithAnyArgs().SaveReceivedSampleAsync(default!, default);
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task WithReadResultsOn_AsksForTheResultOnlyWhenTheDeviceSaysThereIsOne_AndSavesTheSample()
    {
        var noNew = WithNewData(Fixture("optidist-status.xml"), 0);
        var withNew = WithNewData(Fixture("optidist-status.xml"), 1);
        // el ejemplo de resultado trae otro numero de serie: se lo iguala al del equipo consultado
        var result = Fixture("optidist-result.xml").Replace("SerialNumber>00001<", $"SerialNumber>{Serial}<");
        var delivered = false;
        await using var server = new FakeOptiDistServer((request, index) =>
        {
            if (request == OptiDistProtocol.ResultRequest) { delivered = true; return result; }
            if (index < 2) return noNew;          // dos consultas sin novedad
            return delivered ? noNew : withNew;   // despues avisa, hasta que se le pide
        });
        var connector = NewConnector(Device(server.Port, readResults: true));

        connector.Start();
        try
        {
            await WaitUntil(() => delivered && server.Requests.Count >= 5);

            var requests = server.Requests.ToArray();
            requests.Take(3).Should().OnlyContain(r => r == OptiDistProtocol.PollStatusRequest,
                "no se pide el resultado mientras el equipo no avise que hay uno");
            requests.Count(r => r == OptiDistProtocol.ResultRequest).Should().Be(1, "se pide una sola vez");

            await _raw.Received(1).StoreAsync(RawMessageChannel.Poll, Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(),
                "127.0.0.1", Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
            await _samples.Received(1).SaveReceivedSampleAsync(
                Arg.Is<Sample>(s => s.AnalyzerType == "OptiDist" && s.Serial.AsString == Serial && s.RawFormat == "xml" && s.IsDistillation),
                Arg.Any<CancellationToken>());
            connector.Devices.Single().LastSampleId.Should().NotBeNullOrEmpty();
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task IfAnotherDeviceAnswersAtThatAddress_NothingElseIsAskedOfIt()
    {
        var status = WithNewData(Fixture("optidist-status.xml"), 1);
        await using var server = new FakeOptiDistServer((_, _) => status);
        var connector = NewConnector(Device(server.Port, readResults: true, serial: "99999"));

        connector.Start();
        try
        {
            await WaitUntil(() => connector.Devices.Single().LastError is not null);

            connector.Devices.Single().LastError.Should().Contain(Serial).And.Contain("99999");
            server.Requests.Should().OnlyContain(r => r == OptiDistProtocol.PollStatusRequest);
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public void DevicesThatCannotBePolled_AreListedWithTheReason_AndNotContacted()
    {
        var connector = NewConnector(
            Device(1, readResults: true, serial: "A", ip: null),
            // un tipo de equipo que no se consulta: manda sus resultados por red
            Device(1, readResults: true, serial: "B", type: "OptiPMD"),
            Device(1, readResults: true, serial: "C", enabled: false));

        connector.Start();
        try
        {
            connector.Running.Should().BeTrue();
            var devices = connector.Devices;
            devices.Select(d => d.Serial).Should().Equal("A", "B");   // el deshabilitado ni figura
            devices[0].LastError.Should().Contain("direccion");
            devices[1].LastError.Should().Contain("OptiPMD");
        }
        finally { connector.Stop(); }
    }

    // equipo simulado: atiende una conexion y contesta cada pedido con lo que diga "responder"
    private sealed class FakeOptiDistServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly Func<string, int, string> _responder;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptTask;

        public FakeOptiDistServer(Func<string, int, string> responder)
        {
            _responder = responder;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptTask = Task.Run(AcceptLoopAsync);
        }

        public int Port { get; }
        public ConcurrentQueue<string> Requests { get; } = new();

        private async Task AcceptLoopAsync()
        {
            var index = 0;
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    await using var stream = client.GetStream();
                    while (!_cts.IsCancellationRequested)
                    {
                        var request = await ReadXmlAsync(stream, _cts.Token);
                        if (request is null) break;
                        Requests.Enqueue(request);
                        var bytes = Encoding.UTF8.GetBytes(_responder(request, index++));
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

        private static async Task<string?> ReadXmlAsync(NetworkStream stream, CancellationToken ct)
        {
            var buffer = new byte[4096];
            var text = new StringBuilder();
            while (true)
            {
                var read = await stream.ReadAsync(buffer, ct);
                if (read == 0) return null;
                text.Append(Encoding.UTF8.GetString(buffer, 0, read));
                var current = text.ToString();
                if (current.Contains("</OptiDist>", StringComparison.Ordinal)) return current;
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
