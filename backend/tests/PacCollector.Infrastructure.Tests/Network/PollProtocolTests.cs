using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Network.Poll;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Plugins;

namespace PacCollector.Infrastructure.Tests.Network;

// El conector por consulta ya no esta atado al OptiDist: lo propio de cada tipo de
// equipo esta en un IPollProtocol. Aca se prueba con un equipo inventado, de otra
// etiqueta y con otros campos, que pasa por el MISMO conector sin tocarlo.
public class PollProtocolTests
{
    // ── un equipo inventado: etiqueta <OptiTest>, la serie en <sn>, el aviso en <hayResultado> ──

    private sealed class TestInterpreter : IPollResultInterpreter
    {
        public string Id => "optitest-poll";
        public string DisplayName => "Equipo de prueba (por consulta)";
        public string Version => "0.0.1";
        public string Vendor => "tests";
        public IReadOnlyList<string> SupportedTypes => new[] { "OptiTest" };
        public IReadOnlyDictionary<string, FieldMeta> FieldDescriptions { get; } = new Dictionary<string, FieldMeta>();
        public InstrumentTypePresentation Presentation => InstrumentTypePresentation.None;

        public Sample ParseMessage(ReadOnlyMemory<byte> raw, string? sourceIp, DateTimeOffset receivedAt)
        {
            var xml = Encoding.UTF8.GetString(raw.Span);
            return new Sample
            {
                Uuid = Guid.NewGuid().ToString(),
                Serial = AnalyzerSerial.Create(Tag(xml, "sn")),
                AnalyzerType = "OptiTest",
                SampleIdentifier = Tag(xml, "muestra"),
                Extra = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["Valor"] = Tag(xml, "valor") },
                SourceIp = sourceIp,
                ReceivedAt = receivedAt,
                RawJson = xml,
                RawFormat = "xml",
            };
        }
    }

    private sealed class TestProtocol : IPollProtocol
    {
        public string AnalyzerType => "OptiTest";
        public string RootTag => "OptiTest";
        public string StatusRequest => Request("PollStatus");
        public string ResultRequest => Request("Result");
        public PollStatusReading ReadStatus(string statusXml)
            => new(Tag(statusXml, "sn"), Tag(statusXml, "estado"), Tag(statusXml, "hayResultado") == "si");
        public string ReadSampleId(string resultXml) => Tag(resultXml, "muestra");
        public IPollResultInterpreter CreateInterpreter() => new TestInterpreter();

        private static string Request(string argument)
            => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>Get</command><argument>{argument}</argument></Request></OptiTest>";
    }

    // un protocolo que le quiere mandar otra cosa al equipo
    private sealed class WritingProtocol : IPollProtocol
    {
        public string AnalyzerType => "OptiTest";
        public string RootTag => "OptiTest";
        public string StatusRequest => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>Get</command><argument>PollStatus</argument></Request></OptiTest>";
        public string ResultRequest => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>Set</command><argument>SendAllProduct</argument></Request></OptiTest>";
        public PollStatusReading ReadStatus(string statusXml) => new("1", "", false);
        public string ReadSampleId(string resultXml) => "";
        public IPollResultInterpreter CreateInterpreter() => new TestInterpreter();
    }

    // un protocolo con una "confirmacion" que puede ser cualquier cosa
    private sealed class AckProtocol(string command, string argument) : IPollProtocol
    {
        public string AnalyzerType => "OptiTest";
        public string RootTag => "OptiTest";
        public string StatusRequest => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>Get</command><argument>PollStatus</argument></Request></OptiTest>";
        public string ResultRequest => "<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>Get</command><argument>Result</argument></Request></OptiTest>";
        public string? AckRequest => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiTest version=\"1\"><Request><command>{command}</command><argument>{argument}</argument></Request></OptiTest>";
        public PollStatusReading ReadStatus(string statusXml) => new("1", "", false);
        public string ReadSampleId(string resultXml) => "";
        public IPollResultInterpreter CreateInterpreter() => new TestInterpreter();
    }

    private static string Tag(string xml, string name)
        => Regex.Match(xml, $"<{name}>([^<]*)</{name}>").Groups[1].Value;

    private static string Status(bool hasResult)
        => $"<?xml version=\"1.0\"?><OptiTest version=\"1\"><PollStatus><sn>T-77</sn><estado>Listo</estado><hayResultado>{(hasResult ? "si" : "no")}</hayResultado></PollStatus></OptiTest>";

    private const string Result =
        "<?xml version=\"1.0\"?><OptiTest version=\"1\"><Result><sn>T-77</sn><muestra>M-1</muestra><valor>57.0</valor></Result></OptiTest>";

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

    private static Instrument Device(int port, bool readResults, string type = "OptiTest", string serial = "T-77")
        => new(AnalyzerSerial.Create(serial), type, "127.0.0.1", null, DateTimeOffset.UtcNow, DateTimeOffset.UnixEpoch, null, 0, true)
        {
            Connection = InstrumentConnection.Poll,
            PollPort = port,
            PollIntervalMs = 200,
            PollReadResults = readResults,
        };

    private static (PollConnector Connector, InMemorySampleRepository Samples) NewConnector(
        IEnumerable<IPollProtocol> protocols, params Instrument[] catalog)
    {
        var instruments = Substitute.For<IInstrumentRepository>();
        instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(catalog);
        foreach (var i in catalog)
            instruments.FindBySerialAsync(i.Serial.AsString, Arg.Any<CancellationToken>()).Returns(i);

        var plugins = Substitute.For<IPluginRegistry>();
        plugins.FindForType("OptiTest").Returns(new TestInterpreter());
        var raw = Substitute.For<IRawMessageStore>();
        raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
        var samples = new InMemorySampleRepository();
        var processing = new SampleProcessingService(
            plugins, samples, instruments, raw, Substitute.For<IFileWriter>(), Substitute.For<IEventBus>(), TimeProvider.System);
        return (new PollConnector(new FixedConfig(), instruments, new ReceivePollResultUseCase(processing), protocols: protocols), samples);
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(40);
    }

    [Fact]
    public async Task AnInstrumentWithAnotherTag_GoesThroughTheSameConnector()
    {
        var delivered = false;
        await using var server = new FakeServer("OptiTest", request =>
        {
            if (request.Contains("<argument>Result</argument>", StringComparison.Ordinal)) { delivered = true; return Result; }
            return Status(hasResult: !delivered);
        });
        var (connector, samples) = NewConnector(new IPollProtocol[] { new TestProtocol() }, Device(server.Port, readResults: true));

        connector.Start();
        try
        {
            await WaitUntil(() => samples.CountAsync(new SampleQueryFilters()).Result == 1);

            var saved = (await samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 10)).Single();
            saved.AnalyzerType.Should().Be("OptiTest", "el tipo sale del protocolo, no esta escrito en el conector");
            saved.Serial.AsString.Should().Be("T-77");
            saved.SampleIdentifier.Should().Be("M-1");
            saved.Extra["Valor"].Should().Be("57.0");

            await WaitUntil(() => connector.Devices.Single().LastSampleId == "M-1");
            var device = connector.Devices.Single();
            device.Connected.Should().BeTrue();
            device.StatusText.Should().Be("Listo");
            device.LastSampleId.Should().Be("M-1");
            server.Requests.Count(r => r.Contains("<argument>Result</argument>")).Should().Be(1, "el resultado se pide una sola vez");
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task WithReadResultsOff_TheNewInstrumentIsOnlyAskedForItsStatus()
    {
        await using var server = new FakeServer("OptiTest", _ => Status(hasResult: true));
        var (connector, samples) = NewConnector(new IPollProtocol[] { new TestProtocol() }, Device(server.Port, readResults: false));

        connector.Start();
        try
        {
            await WaitUntil(() => server.Requests.Count >= 3);

            server.Requests.Should().OnlyContain(r => r.Contains("<argument>PollStatus</argument>"),
                "\"leer resultados\" apagado vale para cualquier tipo de equipo");
            connector.Devices.Single().PendingResult.Should().BeTrue();
            (await samples.CountAsync(new SampleQueryFilters())).Should().Be(0UL);
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public async Task IfAnotherSerialAnswers_TheNewInstrumentIsNotAskedForAnything()
    {
        await using var server = new FakeServer("OptiTest", _ => Status(hasResult: true));
        var (connector, _) = NewConnector(
            new IPollProtocol[] { new TestProtocol() }, Device(server.Port, readResults: true, serial: "OTRA"));

        connector.Start();
        try
        {
            await WaitUntil(() => connector.Devices.Single().LastError is not null);

            connector.Devices.Single().LastError.Should().Contain("T-77").And.Contain("OTRA");
            server.Requests.Should().NotContain(r => r.Contains("<argument>Result</argument>"));
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public void TheTypesThatCanBePolled_ComeFromTheRegisteredProtocols()
    {
        var (onlyBuiltin, _) = NewConnector(PollProtocols.Builtin);
        var (withTest, _) = NewConnector(PollProtocols.Builtin.Append(new TestProtocol()));

        // el OptiDist (en codigo) y el OptiFlash (por ficha)
        onlyBuiltin.SupportedTypes.Should().BeEquivalentTo(new[] { "OptiDist", "OptiFlash" });
        withTest.SupportedTypes.Should().BeEquivalentTo(new[] { "OptiDist", "OptiFlash", "OptiTest" });
    }

    [Fact]
    public void ATypeWithoutProtocol_IsListedWithTheReason_AndNotContacted()
    {
        var (connector, _) = NewConnector(PollProtocols.Builtin, Device(1, readResults: true, type: "OptiTest"));

        connector.Start();
        try
        {
            connector.Devices.Single().LastError.Should().Be("no hay protocolo de consulta para el tipo OptiTest");
        }
        finally { connector.Stop(); }
    }

    [Fact]
    public void AProtocolThatSendsAnythingButTheTwoReads_IsRejected()
    {
        var act = () => NewConnector(new IPollProtocol[] { new WritingProtocol() });

        act.Should().Throw<ArgumentException>().WithMessage("*solo se le pregunta*");
    }

    [Theory]
    [InlineData("Set", "SendAllResult")]     // otra orden
    [InlineData("Set", "ClaimedByClient")]
    [InlineData("Get", "ResultAck")]
    [InlineData("Set", "ResultAck><x")]
    public void AProtocolWhoseConfirmationIsNotSetResultAck_IsRejected(string command, string argument)
    {
        var act = () => NewConnector(new IPollProtocol[] { new AckProtocol(command, argument) });

        act.Should().Throw<ArgumentException>().WithMessage("*Set ResultAck*");
    }

    [Fact]
    public void TheOnlyOrderAProtocolCanCarry_IsTheConfirmation()
    {
        var act = () => PollProtocols.EnsureKnownRequests(new AckProtocol("Set", "ResultAck"));

        act.Should().NotThrow();
    }

    [Fact]
    public void EveryBuiltinProtocol_OnlyAsks()
    {
        PollProtocols.Builtin.Should().NotBeEmpty();
        foreach (var protocol in PollProtocols.Builtin)
        {
            var check = () => PollProtocols.EnsureKnownRequests(protocol);
            check.Should().NotThrow($"el protocolo de {protocol.AnalyzerType} solo puede traer Get PollStatus, Get Result y la confirmacion");
        }
    }

    [Fact]
    public void TheOptiDist_IsNowOneProtocolAmongOthers_WithTheSameRequestsAsBefore()
    {
        var optidist = PollProtocols.Builtin.Single(p => p.AnalyzerType == "OptiDist");

        optidist.RootTag.Should().Be("OptiDist");
        optidist.StatusRequest.Should().Be(OptiDistProtocol.PollStatusRequest);
        optidist.ResultRequest.Should().Be(OptiDistProtocol.ResultRequest);
        Encoding.UTF8.GetByteCount(optidist.StatusRequest).Should().Be(143, "el pedido no cambio ni un byte");
        Encoding.UTF8.GetByteCount(optidist.ResultRequest).Should().Be(139);
        optidist.AckRequest.Should().BeNull("al OptiDist no se le confirma nada");

        var status = optidist.ReadStatus(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "optidist-status.xml")));
        status.SerialNumber.Should().Be("15003");
        status.HasNewResult.Should().BeTrue();
    }

    [Fact]
    public void TheResultInterpreters_AreRegisteredFromTheProtocols()
    {
        var plugins = PluginRegistryImpl.LoadBuiltin().List();

        var poll = plugins.Where(p => p.Kind == "poll").ToList();
        poll.Should().HaveCount(PollProtocols.Builtin.Count);
        poll.SelectMany(p => p.SupportedTypes).Should().BeEquivalentTo(PollProtocols.Builtin.Select(p => p.AnalyzerType));
    }

    // equipo simulado, de la etiqueta que se le diga
    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly string _close;
        private readonly Func<string, string> _responder;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptTask;

        public FakeServer(string rootTag, Func<string, string> responder)
        {
            _close = $"</{rootTag}>";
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
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    await using var stream = client.GetStream();
                    var buffer = new byte[4096];
                    var text = new StringBuilder();
                    while (!_cts.IsCancellationRequested)
                    {
                        var read = await stream.ReadAsync(buffer, _cts.Token);
                        if (read == 0) break;
                        text.Append(Encoding.UTF8.GetString(buffer, 0, read));
                        if (!text.ToString().Contains(_close, StringComparison.Ordinal)) continue;
                        var request = text.ToString();
                        text.Clear();
                        Requests.Enqueue(request);
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(_responder(request)), _cts.Token);
                        await stream.FlushAsync(_cts.Token);
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (IOException) { }
                catch (SocketException) { }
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
