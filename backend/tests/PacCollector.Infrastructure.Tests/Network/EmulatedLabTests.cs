using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;
using PacCollector.Infrastructure.Network;
using PacCollector.Infrastructure.Network.Poll;
using PacCollector.Infrastructure.Persistence;
using PacCollector.Infrastructure.Plugins;
using PacCollector.MockDevice.Emulation;

namespace PacCollector.Infrastructure.Tests.Network;

// EL EMULADOR DE EQUIPOS CONTRA EL PROGRAMA DE VERDAD.
//
// De un lado, las tres recepciones reales del programa (por red, por impresion y por
// consulta) con todos los tipos de equipo que trae incorporados. Del otro, el emulador
// (pac-mock) haciendo de equipo. Todo por sockets reales en esta misma maquina.
//
// Cada prueba hace que un equipo emulado termine un ensayo y mira que al programa le
// llegue la muestra, y cuantos pedidos le mando el programa al equipo.
public class EmulatedLabTests
{
    private sealed class FixedConfig : IConfigStore
    {
        private readonly AppConfig _config;
        public FixedConfig(AppConfig config) => _config = config;
        public event EventHandler<AppConfig>? Changed { add { } remove { } }
        public AppConfig Snapshot() => _config.Clone();
        public void Replace(AppConfig newConfig) => throw new NotSupportedException();
        public AppConfig Update(Action<AppConfig> change) => throw new NotSupportedException();
    }

    private static ushort FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = (ushort)((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static ushort FreeUdpPort()
    {
        using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return (ushort)((IPEndPoint)u.Client.LocalEndPoint!).Port;
    }

    // el programa: sus tres recepciones andando en puertos libres
    private sealed class Collector : IDisposable
    {
        private readonly LimsEthernetConnector _lims;
        private readonly PrintConnector _print;
        private readonly PollConnector _poll;

        public InMemorySampleRepository Samples { get; } = new();
        public ushort UdpPort { get; } = FreeUdpPort();
        public ushort TcpPort { get; } = FreeTcpPort();
        public ushort PrintPort { get; } = FreeTcpPort();
        public ushort RawPort { get; } = FreeTcpPort();
        public PollConnector Poll => _poll;

        // cuantos mensajes marco el programa como repetidos
        private int _duplicates;
        public int Duplicates => Volatile.Read(ref _duplicates);

        private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();

        public Collector()
        {
            var config = new AppConfig();
            config.General.SelectedIp = "127.0.0.1";
            config.General.LimsUdpPort = UdpPort;
            config.General.LimsTcpPort = TcpPort;
            config.General.LimsReadTimeoutMs = 3000;
            config.General.PrintPort = PrintPort;
            config.General.PrintExtraPorts = [RawPort];
            config.General.PrintReadTimeoutMs = 2000;
            config.General.PrintIdleGapMs = 300;
            config.General.ShutdownGraceMs = 500;
            config.General.PollReconnectDelayMs = 200;
            config.General.PollReceiveTimeoutMs = 2000;
            config.General.PollConnectTimeoutMs = 2000;
            var store = new FixedConfig(config);

            var instruments = _instruments;
            instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Instrument>());

            var raw = Substitute.For<IRawMessageStore>();
            raw.StoreAsync(default, default, default!, default, default, default).ReturnsForAnyArgs(1L);
            raw.When(r => r.MarkAsync(Arg.Any<long>(), RawMessageStatus.Duplicate, Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()))
                .Do(_ => Interlocked.Increment(ref _duplicates));
            var events = Substitute.For<IEventBus>();
            var processing = new SampleProcessingService(
                PluginRegistryImpl.LoadBuiltin(), Samples, instruments, raw, Substitute.For<IFileWriter>(), events, TimeProvider.System);

            _lims = new LimsEthernetConnector(store, new HandleBeaconUseCase(events, instruments, TimeProvider.System), new ReceiveSampleUseCase(processing));
            _print = new PrintConnector(store, new ReceivePrintUseCase(processing));
            _poll = new PollConnector(store, instruments, new ReceivePollResultUseCase(processing));

            _lims.Start();
            _print.Start();
            _lims.LastError.Should().BeNull();
            _print.LastError.Should().BeNull();
        }

        // carga en el programa los equipos por consulta y empieza a consultarlos
        public void Watch(params Instrument[] catalog)
        {
            _instruments.ListAllAsync(Arg.Any<CancellationToken>()).Returns(catalog);
            foreach (var i in catalog)
                _instruments.FindBySerialAsync(i.Serial.AsString, Arg.Any<CancellationToken>()).Returns(i);
            _poll.Start();
        }

        public LabConfig LabConfig(params LabInstrumentConfig[] instruments) => new()
        {
            CollectorHost = "127.0.0.1",
            LimsUdpPort = UdpPort,
            PrintPort = PrintPort,
            RawPrintPort = RawPort,
            ControlPort = 0,
            Bind = "127.0.0.1",
            Instruments = instruments.ToList(),
        };

        public async Task<IReadOnlyList<Sample>> SavedAsync()
            => await Samples.ListPaginatedAsync(new SampleQueryFilters(), 0, 100);

        public async Task<IReadOnlyList<Sample>> WaitForSamplesAsync(int expected, int timeoutMs = 10_000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < until && (await SavedAsync()).Count < expected) await Task.Delay(50);
            return await SavedAsync();
        }

        public void Dispose()
        {
            _poll.Stop();
            _print.Stop();
            _lims.Stop();
        }
    }

    private static Instrument Catalogued(PollInstrument device, bool ack = false)
        => new(AnalyzerSerial.Create(device.Serial), device.AnalyzerType, "127.0.0.1", null, DateTimeOffset.UtcNow, DateTimeOffset.UnixEpoch, null, 0, true)
        {
            Connection = InstrumentConnection.Poll,
            PollPort = device.Port,
            PollIntervalMs = 100,
            PollReadResults = true,
            PollAckResults = ack,
        };

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 8000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < until) await Task.Delay(40);
    }

    // un equipo por consulta emulado, ya encendido, y el programa consultandolo
    private static async Task<(PollInstrument Device, Collector Collector)> StartPollAsync(PollModel model, string serial, bool ack)
    {
        var device = new PollInstrument(model, serial, "emulado", 0, IPAddress.Loopback, new EmulatorLog());
        await device.StartAsync();
        var collector = new Collector();
        collector.Watch(Catalogued(device, ack));
        return (device, collector);
    }

    private static RunInfo Run(int number, string sample)
    {
        var end = new DateTime(2026, 12, 4, 10, 0, 0).AddMinutes(number);
        return new RunInfo(number, sample, "EMULADOR", end.AddMinutes(-25), end);
    }

    // ── equipos que envian solos por la red ─────────────────────────────────────

    [Theory]
    [InlineData("optipmd", "OptiPMD")]
    [InlineData("opticpp", "OptiCPP")]
    [InlineData("optifzp", "OptiFZP")]
    [InlineData("optifpp", "OptiFPP")]
    [InlineData("optimpp", "OptiMPP")]
    [InlineData("optimvd", "OptiMVD")]
    [InlineData("optifuel", "OptiFuel")]
    public async Task AnInstrumentThatSendsByNetwork_DeliversEachRunAsASample(string model, string expectedType)
    {
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(new LabInstrumentConfig { Serial = "90001", Model = model, Name = "emulado" }));

        var first = await lab.FinishRunAsync("90001");
        var second = await lab.FinishRunAsync("90001", "MUESTRA B");

        first.Ok.Should().BeTrue(first.Detail);
        second.Ok.Should().BeTrue(second.Detail);
        var saved = await collector.WaitForSamplesAsync(2);
        saved.Should().HaveCount(2, "cada ensayo es una muestra nueva");
        saved.Should().OnlyContain(s => s.AnalyzerType == expectedType && s.Serial.AsString == "90001");
        saved.Select(s => s.SampleIdentifier).Should().BeEquivalentTo("EMU-0001", "MUESTRA B");
        saved.Should().OnlyContain(s => s.Operator == "EMULADOR");
        saved.Should().OnlyContain(s => s.StartAt != null);
    }

    [Fact]
    public async Task TheOptiPmdByNetwork_BringsItsDistillationCurve()
    {
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(new LabInstrumentConfig { Serial = "90001", Model = "optipmd" }));

        (await lab.FinishRunAsync("90001")).Ok.Should().BeTrue();

        var sample = (await collector.WaitForSamplesAsync(1)).Should().ContainSingle().Subject;
        sample.IsDistillation.Should().BeTrue();
        sample.Distillation.Should().NotBeNull();
        sample.Distillation!.Ibp.Should().BeApproximately(151.9, 0.01);
        sample.Distillation.Curve.Points.Should().HaveCount(11);
        sample.EndOfTest.Should().BeTrue();
    }

    [Fact]
    public async Task WithTheProgramStopped_TheInstrumentReportsThatNobodyAnswered()
    {
        var collector = new Collector();
        var config = collector.LabConfig(new LabInstrumentConfig { Serial = "90001", Model = "optifuel" });
        collector.Dispose();
        var device = new PushInstrument(PushModel.OptiFuel, "90001", "emulado", "127.0.0.1", config.LimsUdpPort, new EmulatorLog(), timeoutMs: 400);

        var outcome = await device.FinishRunAsync(Run(1, "M1"), CancellationToken.None);

        outcome.Ok.Should().BeFalse();
        device.Snapshot().LastError.Should().NotBeNull();
    }

    // ── equipos que imprimen el informe ─────────────────────────────────────────

    [Theory]
    [InlineData("optipmd-print", "OptiPMD", "90001")]
    [InlineData("opticpp-print", "OptiCPP", "90001")]
    [InlineData("optifzp-print", "OptiFZP", "90001")]
    [InlineData("optidist-print", "OptiDist", "90102")]
    public async Task AnInstrumentThatPrints_DeliversEachRunAsASample(string model, string expectedType, string serial)
    {
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(new LabInstrumentConfig { Serial = serial, Model = model, Name = "emulado" }));

        var first = await lab.FinishRunAsync(serial);
        var second = await lab.FinishRunAsync(serial, "MUESTRA B");

        first.Ok.Should().BeTrue(first.Detail);
        second.Ok.Should().BeTrue(second.Detail);
        var saved = await collector.WaitForSamplesAsync(2);
        saved.Should().HaveCount(2, "cada ensayo es una muestra nueva");
        saved.Should().OnlyContain(s => s.AnalyzerType == expectedType && s.Serial.AsString == serial);
        saved.Select(s => s.SampleIdentifier).Should().BeEquivalentTo("EMU-0001", "MUESTRA B");
        saved.Should().OnlyContain(s => s.Operator == "EMULADOR");
        saved.Should().OnlyContain(s => s.StartAt != null);
    }

    [Fact]
    public void TheOptiDistThatPrints_NeedsAFiveDigitSerial()
    {
        var create = () => new PrintInstrument(PrintModel.OptiDist, "ABC", "emulado", "127.0.0.1", 9100, new EmulatorLog());

        create.Should().Throw<ArgumentException>().WithMessage("*5 digitos*");
    }

    // ── OptiDist por consulta ──────────────────────────────────────────────────

    [Fact]
    public async Task TheOptiDist_DeliversEachResultOnce_AndStopsOfferingIt()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiDist, "90101", ack: false);
        await using var _ = device;
        using var __ = collector;

        await device.FinishRunAsync(Run(1, "DIST-1"), CancellationToken.None);
        await collector.WaitForSamplesAsync(1);
        await device.FinishRunAsync(Run(2, "DIST-2"), CancellationToken.None);
        var saved = await collector.WaitForSamplesAsync(2);

        saved.Select(s => s.SampleIdentifier).Should().BeEquivalentTo("DIST-1", "DIST-2");
        saved.Should().OnlyContain(s => s.AnalyzerType == "OptiDist" && s.Serial.AsString == "90101");
        var state = device.Snapshot();
        state.Waiting.Should().Be(0);
        state.ResultRequests.Should().Be(2, "cada resultado se pide una sola vez");
        state.AckRequests.Should().Be(0, "al OptiDist no se le confirma nada");
        state.UnknownRequests.Should().Be(0, "el programa solo manda los pedidos permitidos");
    }

    [Fact]
    public async Task TheOptiDist_WithTwoResultsWaiting_DeliversBoth()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiDist, "90101", ack: false);
        await using var _ = device;
        using var __ = collector;

        await device.FinishRunAsync(Run(1, "DIST-1"), CancellationToken.None);
        await device.FinishRunAsync(Run(2, "DIST-2"), CancellationToken.None);
        var saved = await collector.WaitForSamplesAsync(2);

        saved.Select(s => s.SampleIdentifier).Should().BeEquivalentTo("DIST-1", "DIST-2");
        device.Snapshot().Waiting.Should().Be(0);
    }

    // ── OptiFlash por consulta ─────────────────────────────────────────────────

    [Fact]
    public async Task TheOptiFlash_WithConfirmationOn_HandsOverItsWholeQueue()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiFlash, "90201", ack: true);
        await using var _ = device;
        using var __ = collector;

        await device.FinishRunAsync(Run(1, "FLASH-1"), CancellationToken.None);
        await device.FinishRunAsync(Run(2, "FLASH-2"), CancellationToken.None);
        await device.FinishRunAsync(Run(3, "FLASH-3"), CancellationToken.None);
        var saved = await collector.WaitForSamplesAsync(3);
        await WaitUntil(() => device.Snapshot().Waiting == 0);

        saved.Select(s => s.SampleIdentifier).Should().BeEquivalentTo("FLASH-1", "FLASH-2", "FLASH-3");
        saved.Should().OnlyContain(s => s.AnalyzerType == "OptiFlash" && s.Serial.AsString == "90201" && s.Operator == "EMULADOR");
        var state = device.Snapshot();
        state.Waiting.Should().Be(0, "el programa confirmo los tres");
        state.ResultRequests.Should().Be(3, "cada resultado se pide una sola vez");
        state.AckRequests.Should().Be(3);
        state.UnknownRequests.Should().Be(0);
    }

    [Fact]
    public async Task TheOptiFlash_WithConfirmationOff_IsAskedOnce_AndKeepsOfferingTheResult()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiFlash, "90201", ack: false);
        await using var _ = device;
        using var __ = collector;

        await device.FinishRunAsync(Run(1, "FLASH-1"), CancellationToken.None);
        await collector.WaitForSamplesAsync(1);
        // varias consultas de estado mas: el equipo sigue avisando que tiene el resultado
        var statusBefore = device.Snapshot().StatusRequests;
        await WaitUntil(() => device.Snapshot().StatusRequests >= statusBefore + 8);

        (await collector.SavedAsync()).Should().ContainSingle();
        var state = device.Snapshot();
        state.Waiting.Should().Be(1, "sin confirmacion el OptiFlash no lo da por entregado");
        state.ResultRequests.Should().Be(1, "no se vuelve a pedir el mismo resultado en cada consulta");
        state.AckRequests.Should().Be(0);
    }

    [Fact]
    public async Task TheOptiFlash_ThatIgnoresTheConfirmation_DoesNotMakeTheProgramLoop()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiFlash, "90201", ack: true);
        await using var _ = device;
        using var __ = collector;
        device.IgnoresAck = true;

        await device.FinishRunAsync(Run(1, "FLASH-1"), CancellationToken.None);
        await collector.WaitForSamplesAsync(1);
        var statusBefore = device.Snapshot().StatusRequests;
        await WaitUntil(() => device.Snapshot().StatusRequests >= statusBefore + 10);

        (await collector.SavedAsync()).Should().ContainSingle("el mismo resultado no se guarda dos veces");
        device.Snapshot().ResultRequests.Should().BeLessThanOrEqualTo(3, "el programa no se queda pidiendo lo mismo");
    }

    [Fact]
    public async Task TheOptiFlash_ThatDoesNotAnswerTheConfirmation_IsReconnected_WithoutRepeatingTheSample()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiFlash, "90201", ack: true);
        await using var _ = device;
        using var __ = collector;
        device.SilentOnAck = true;

        await device.FinishRunAsync(Run(1, "FLASH-1"), CancellationToken.None);
        await collector.WaitForSamplesAsync(1);
        await WaitUntil(() => device.Snapshot().AckRequests >= 1);
        // el programa corta la conexion y vuelve a conectarse: sigue consultando el estado
        var statusBefore = device.Snapshot().StatusRequests;
        await WaitUntil(() => device.Snapshot().StatusRequests >= statusBefore + 10, 15_000);

        device.Snapshot().StatusRequests.Should().BeGreaterThanOrEqualTo(statusBefore + 10, "el programa se volvio a conectar");
        (await collector.SavedAsync()).Should().ContainSingle("el mismo resultado no se guarda dos veces");
        // El resultado queda sin confirmar. El programa lo vuelve a pedir y a confirmar recien a los
        // 5 minutos (DevicePoller.DefaultSameResultRecheckMs), no en cada consulta.
        var state = device.Snapshot();
        state.Waiting.Should().Be(1);
        state.ResultRequests.Should().Be(1, "no se vuelve a pedir el mismo resultado en cada consulta");
        state.AckRequests.Should().Be(1);
    }

    [Fact]
    public async Task APolledInstrument_TurnedOffAndOn_IsReadAgain()
    {
        var (device, collector) = await StartPollAsync(PollModel.OptiDist, "90101", ack: false);
        await using var _ = device;
        using var __ = collector;
        await WaitUntil(() => collector.Poll.Devices.Single().Connected);

        await device.SetPowerAsync(false);
        await WaitUntil(() => !collector.Poll.Devices.Single().Connected);
        collector.Poll.Devices.Single().Connected.Should().BeFalse("el equipo esta apagado");

        // mientras esta apagado termina un ensayo (queda guardado en el equipo)
        await device.FinishRunAsync(Run(1, "DIST-1"), CancellationToken.None);
        await device.SetPowerAsync(true);
        var saved = await collector.WaitForSamplesAsync(1);

        saved.Should().ContainSingle().Which.SampleIdentifier.Should().Be("DIST-1");
        collector.Poll.Devices.Single().Connected.Should().BeTrue();
    }

    [Fact]
    public async Task APolledInstrument_DoesNotAnswerAnythingElse()
    {
        var device = new PollInstrument(PollModel.OptiFlash, "90201", "emulado", 0, IPAddress.Loopback, new EmulatorLog());
        await using var _ = device;
        await device.StartAsync();
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, device.Port);
        var stream = client.GetStream();
        stream.ReadTimeout = 500;

        // un pedido que el programa no debe mandar nunca
        await stream.WriteAsync("<?xml version=\"1.0\" encoding=\"UTF-8\"?><OptiFlash version=\"1\"><Request><command>Set</command><argument>ClaimedByClient</argument></Request></OptiFlash>"u8.ToArray());
        await WaitUntil(() => device.Snapshot().UnknownRequests == 1, 3000);

        device.Snapshot().UnknownRequests.Should().Be(1);
        var read = () => stream.Read(new byte[16], 0, 16);
        read.Should().Throw<IOException>("el equipo emulado no contesta un pedido que no conoce");
    }

    // ── resultados repetidos ───────────────────────────────────────────────────

    [Theory]
    [InlineData("optifuel")]          // por red
    [InlineData("optipmd")]           // por red
    [InlineData("optipmd-print")]     // impresion con respuesta (IPP)
    [InlineData("optidist-print")]    // impresion en crudo
    public async Task AnInstrumentThatSendsItsLastRunAgain_IsRecognizedAsRepeated(string model)
    {
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(new LabInstrumentConfig { Serial = "90102", Model = model, Name = "emulado" }));

        (await lab.FinishRunAsync("90102", "REP-1")).Ok.Should().BeTrue();
        await collector.WaitForSamplesAsync(1);
        var repeated = await lab.RepeatLastRunAsync("90102");
        await WaitUntil(() => collector.Duplicates == 1);

        repeated.Ok.Should().BeTrue(repeated.Detail);
        collector.Duplicates.Should().Be(1, "el programa reconoce el mensaje repetido");
        (await collector.SavedAsync()).Should().ContainSingle("el repetido no se guarda otra vez")
            .Which.SampleIdentifier.Should().Be("REP-1");
        var state = lab.Snapshot().Single();
        state.RunsFinished.Should().Be(1, "repetir no es un ensayo nuevo");
        state.Repeats.Should().Be(1);
        state.LastSample.Should().Be("REP-1");
    }

    [Theory]
    [InlineData(false)]   // OptiDist: da el resultado por entregado al pedirlo
    [InlineData(true)]    // OptiFlash: espera la confirmacion
    public async Task APolledInstrumentThatOffersItsLastResultAgain_IsReadAgain_ButNothingIsAdded(bool optiFlash)
    {
        var (device, collector) = await StartPollAsync(optiFlash ? PollModel.OptiFlash : PollModel.OptiDist, "90101", ack: optiFlash);
        await using var _ = device;
        using var __ = collector;

        await device.FinishRunAsync(Run(1, "REP-1"), CancellationToken.None);
        await collector.WaitForSamplesAsync(1);
        await WaitUntil(() => device.Snapshot().Waiting == 0);
        // el programa tiene que haber visto que el equipo ya no ofrece nada
        var polls = device.Snapshot().StatusRequests;
        await WaitUntil(() => device.Snapshot().StatusRequests > polls);

        var repeated = await device.RepeatLastRunAsync(CancellationToken.None);
        await WaitUntil(() => collector.Duplicates == 1);
        await WaitUntil(() => device.Snapshot().Waiting == 0);

        repeated.Ok.Should().BeTrue(repeated.Detail);
        collector.Duplicates.Should().Be(1, "el programa reconoce el resultado repetido");
        (await collector.SavedAsync()).Should().ContainSingle("el repetido no se guarda otra vez");
        var state = device.Snapshot();
        state.Waiting.Should().Be(0, "el equipo deja de ofrecer el repetido");
        state.RunsFinished.Should().Be(1);
        state.Repeats.Should().Be(1);
        state.ResultRequests.Should().Be(2, "el ensayo y su repeticion se piden una vez cada uno");
        state.AckRequests.Should().Be(optiFlash ? 2 : 0);
        state.UnknownRequests.Should().Be(0);
    }

    [Fact]
    public async Task RepeatingIsRefused_WithNoRunYet_OrWithAResultStillWaiting()
    {
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(
            new LabInstrumentConfig { Serial = "90001", Model = "optifuel" },
            new LabInstrumentConfig { Serial = "90002", Model = "optipmd-print" },
            new LabInstrumentConfig { Serial = "90201", Model = "optiflash", Port = 0 }));
        await lab.StartAsync();

        var push = await lab.RepeatLastRunAsync("90001");
        var print = await lab.RepeatLastRunAsync("90002");
        var poll = await lab.RepeatLastRunAsync("90201");
        var missing = await lab.RepeatLastRunAsync("NOEXISTE");
        // nadie consulta al OptiFlash: su resultado queda en espera
        await lab.FinishRunAsync("90201", "FLASH-1");
        var waiting = await lab.RepeatLastRunAsync("90201");

        foreach (var outcome in new[] { push, print, poll })
        {
            outcome.Ok.Should().BeFalse();
            outcome.Detail.Should().Contain("ningun ensayo");
        }
        missing.Ok.Should().BeFalse();
        waiting.Ok.Should().BeFalse();
        waiting.Detail.Should().Contain("en espera");
        var flash = lab.Snapshot().Single(i => i.Serial == "90201");
        flash.Waiting.Should().Be(1, "el repetido no se agrega detras de uno que no se retiro");
        flash.Repeats.Should().Be(0);
        (await collector.SavedAsync()).Should().BeEmpty();
    }

    // ── el laboratorio entero ──────────────────────────────────────────────────

    [Fact]
    public async Task TheWholeLab_OneRunOnEveryInstrument_AllArrive()
    {
        // el laboratorio por defecto, con los equipos por consulta en puertos libres
        var config = LabConfig.Default();
        foreach (var item in config.Instruments) item.Port = 0;
        using var collector = new Collector();
        await using var lab = new Lab(collector.LabConfig(config.Instruments.ToArray()));
        await lab.StartAsync();
        collector.Watch(lab.Instruments.OfType<PollInstrument>().Select(d => Catalogued(d, ack: d.NeedsAck)).ToArray());

        var outcomes = await lab.FinishRunOnAllAsync();

        outcomes.Should().OnlyContain(o => o.Outcome.Ok, string.Join(" | ", outcomes.Where(o => !o.Outcome.Ok).Select(o => $"{o.Serial}: {o.Outcome.Detail}")));
        var saved = await collector.WaitForSamplesAsync(config.Instruments.Count, 20_000);
        saved.Select(s => s.Serial.AsString).Should().BeEquivalentTo(config.Instruments.Select(i => i.Serial),
            "llega una muestra de cada equipo emulado");
        saved.Select(s => s.AnalyzerType).Distinct().Should().BeEquivalentTo(
            "OptiDist", "OptiFlash", "OptiFuel", "OptiPMD", "OptiCPP", "OptiFZP", "OptiFPP", "OptiMPP", "OptiMVD");
        await WaitUntil(() => lab.Snapshot().All(i => i.Waiting == 0));
        lab.Snapshot().Should().OnlyContain(i => i.Waiting == 0 && i.UnknownRequests == 0);
    }

    [Fact]
    public void TheLab_RejectsARepeatedSerial_AndAnUnknownModel()
    {
        var repeated = () => new Lab(new LabConfig
        {
            Instruments =
            {
                new() { Serial = "1", Model = "optifuel" },
                new() { Serial = "1", Model = "optipmd" },
            },
        });
        var unknown = () => new Lab(new LabConfig { Instruments = { new() { Serial = "1", Model = "optinada" } } });

        repeated.Should().Throw<ArgumentException>().WithMessage("*repetido*");
        unknown.Should().Throw<ArgumentException>().WithMessage("*no conoce*");
    }

    // ── el panel ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task ThePanel_ShowsTheInstruments_AndFinishesARunOnRequest()
    {
        var port = FreeTcpPort();
        await using var lab = new Lab(new LabConfig
        {
            Bind = "127.0.0.1",
            ControlPort = port,
            Instruments = { new() { Serial = "90201", Model = "optiflash", Name = "OptiFlash emulado", Port = 0 } },
        });
        await lab.StartAsync();
        await using var panel = new ControlPanel(lab, port);
        panel.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        var page = await http.GetStringAsync("");
        using var run = await http.PostAsync("api/instruments/90201/run?sample=PANEL-1", new StringContent(""));
        using var fault = await http.PostAsync("api/instruments/90201/fault?ignoreAck=true", new StringContent(""));
        // el resultado de PANEL-1 sigue en espera: el panel contesta que todavia no se puede repetir
        using var repeat = await http.PostAsync("api/instruments/90201/repeat", new StringContent(""));
        using var repeatOutcome = JsonDocument.Parse(await repeat.Content.ReadAsStringAsync());
        using var state = JsonDocument.Parse(await http.GetStringAsync("api/state"));
        using var missing = await http.PostAsync("api/instruments/NOEXISTE/run", new StringContent(""));
        using var foreign = new HttpRequestMessage(HttpMethod.Post, "api/run-all") { Content = new StringContent("") };
        foreign.Headers.Add("Origin", "http://otro-sitio.example");
        using var rejected = await http.SendAsync(foreign);

        page.Should().Contain("Emulador de equipos");
        page.Should().Contain("Repetir el ultimo");
        run.IsSuccessStatusCode.Should().BeTrue();
        repeat.IsSuccessStatusCode.Should().BeTrue();
        repeatOutcome.RootElement.GetProperty("ok").GetBoolean().Should().BeFalse();
        repeatOutcome.RootElement.GetProperty("detail").GetString().Should().Contain("en espera");
        fault.IsSuccessStatusCode.Should().BeTrue();
        var instrument = state.RootElement.GetProperty("instruments")[0];
        instrument.GetProperty("serial").GetString().Should().Be("90201");
        instrument.GetProperty("waiting").GetInt32().Should().Be(1);
        instrument.GetProperty("lastSample").GetString().Should().Be("PANEL-1");
        instrument.GetProperty("ignoresAck").GetBoolean().Should().BeTrue();
        state.RootElement.GetProperty("log").GetArrayLength().Should().BeGreaterThan(0);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        rejected.StatusCode.Should().Be(HttpStatusCode.Forbidden, "el panel no acepta pedidos que salen de otra pagina");
    }

    // ── los moldes ─────────────────────────────────────────────────────────────

    [Fact]
    public void TheTemplates_DoNotCarryNamesFromTheLaboratory()
    {
        // los moldes salen de mensajes reales: no tienen que llevar muestras ni operadores del laboratorio
        var names = new[] { "Paula", "GIANI", "Salcedo", "LUIS", "IRAM 2 2024", "LXV10", "CC GO 0818", "go10 14hs", "yt24 c", "YPF", "LB_70" };
        var templates = new[]
        {
            "optidist-status.xml", "optidist-result.xml", "optiflash-status.xml", "optiflash-result.xml", "optifuel-result.json",
            "optipmd-print.bin", "opticpp-print.bin", "optifzp-print.bin", "optidist-print.bin",
        };

        foreach (var template in templates)
        {
            var text = Templates.Text(template);
            foreach (var name in names)
                text.Should().NotContain(name, $"el molde {template} no tiene que llevar \"{name}\"");
        }
    }
}
