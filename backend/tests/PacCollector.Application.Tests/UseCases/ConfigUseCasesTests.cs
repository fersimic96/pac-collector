using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Dtos;
using PacCollector.Application.Services;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.UseCases;

public class UpdateConfigUseCaseTests
{
    private readonly FakeConfigStore _store = new();
    private readonly IListenerControl _listeners = Substitute.For<IListenerControl>();

    private UpdateConfigUseCase Sut() => new(_store, _listeners);

    [Fact]
    public void ValidConfig_IsSaved()
    {
        var cfg = new AppConfig();
        cfg.General.Delimiter = "|";

        var result = Sut().Execute(cfg);

        result.Ok.Should().BeTrue();
        _store.Snapshot().General.Delimiter.Should().Be("|");
    }

    [Fact]
    public void InvalidConfig_IsRejectedAndNotSaved()
    {
        var cfg = new AppConfig();
        cfg.General.Delimiter = "";

        var result = Sut().Execute(cfg);

        result.Ok.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
        _store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public void NullConfig_IsRejected()
    {
        Sut().Execute(null).Ok.Should().BeFalse();
        _store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public void ConfigWithNullSection_IsRejectedInsteadOfThrowing()
    {
        var cfg = new AppConfig { General = null! };

        var result = Sut().Execute(cfg);

        result.Ok.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Contains("general"));
        _store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public void ChangingAnnouncedIp_RestartsLimsReception_WhenItWasRunning()
    {
        _listeners.LimsRunning.Returns(true);
        var cfg = new AppConfig();
        cfg.General.SelectedIp = "192.168.1.10";

        Sut().Execute(cfg);

        Received.InOrder(() =>
        {
            _listeners.StopLims();
            _listeners.StartLims();
        });
    }

    [Fact]
    public void ChangingAnnouncedIp_DoesNotStartReception_WhenItWasStopped()
    {
        _listeners.LimsRunning.Returns(false);
        var cfg = new AppConfig();
        cfg.General.SelectedIp = "192.168.1.10";

        Sut().Execute(cfg);

        _listeners.DidNotReceive().StartLims();
    }

    [Fact]
    public void ChangingPrintPort_RestartsPrintReception_WhenItWasRunning()
    {
        _listeners.PrintRunning.Returns(true);
        var cfg = new AppConfig();
        cfg.General.PrintPort = 9100;

        Sut().Execute(cfg);

        Received.InOrder(() =>
        {
            _listeners.StopPrint();
            _listeners.StartPrint();
        });
    }

    [Fact]
    public void ChangingSomethingElse_DoesNotRestartAnything()
    {
        _listeners.LimsRunning.Returns(true);
        _listeners.PrintRunning.Returns(true);
        var cfg = new AppConfig();
        cfg.General.Delimiter = ",";

        Sut().Execute(cfg);

        _listeners.DidNotReceive().StopLims();
        _listeners.DidNotReceive().StopPrint();
    }
}

public class SetInstrumentRouteUseCaseTests
{
    private readonly IInstrumentRepository _instruments = Substitute.For<IInstrumentRepository>();

    // una cola que solo anota para que equipos se pidio la bajada
    private static (FolderDeliveryQueue Queue, List<string> Asked) RecordingQueue(ISampleRepository? samples = null)
    {
        var asked = new List<string>();
        var queue = new FolderDeliveryQueue(samples ?? Substitute.For<ISampleRepository>(), (serial, _) =>
        {
            lock (asked) asked.Add(serial);
            return Task.CompletedTask;
        });
        return (queue, asked);
    }

    // ── como esta escrita la carpeta ─────────────────────────────────────────

    private static IHostInfo Machine(string os, bool inDocker)
    {
        var host = Substitute.For<IHostInfo>();
        host.OsPlatform().Returns(os);
        host.InContainer().Returns(inDocker);
        host.SharedFolder().Returns(inDocker ? "/export" : null);
        return host;
    }

    private static IFolderProbe Disk(FolderOnDisk whatIsThere)
    {
        var probe = Substitute.For<IFolderProbe>();
        probe.Look(Arg.Any<string>()).Returns(whatIsThere);
        return probe;
    }

    private static readonly IHostInfo Docker = Machine("linux", inDocker: true);

    [Theory]
    [InlineData(@"C:\Users\rocio\Desktop\salida")]
    [InlineData("D:/lims/entrada")]
    [InlineData(@"\\nuc\lims\LB_701_DEST_OPTIDIST")]
    public async Task InDocker_AWindowsFolder_IsRejected_AndTheMessageSaysHowToWriteIt(string windowsFolder)
    {
        var store = new FakeConfigStore(new AppConfig());
        var (queue, asked) = RecordingQueue();
        var sut = new SetInstrumentRouteUseCase(store, _instruments, queue, Docker, Disk(FolderOnDisk.Missing));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderFormat: "lims_ethernet", HotFolderDir: windowsFolder));
        await queue.WhenIdleAsync();

        result.Ok.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Should().Contain(windowsFolder).And.Contain("es una carpeta de Windows").And.Contain("dentro de Docker").And.Contain("/export/LB_706");
        store.Snapshot().InstrumentRoutes.Should().NotContainKey("15003", "una carpeta que no puede funcionar no se guarda");
        asked.Should().BeEmpty();
    }

    [Theory]
    [InlineData("LB_706")]
    [InlineData("export/LB_706")]
    public async Task AFolderThatIsNotAFullPath_IsRejected(string folder)
    {
        var store = new FakeConfigStore(new AppConfig());
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: Docker);

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: folder));

        result.Ok.Should().BeFalse();
        result.Errors.Single().Should().Contain("no es una ruta completa").And.Contain("/export/");
        store.Snapshot().InstrumentRoutes.Should().NotContainKey("15003");
    }

    [Fact]
    public async Task InDocker_AFolderUnderExport_ThatExists_IsSavedWithoutWarnings()
    {
        var store = new FakeConfigStore(new AppConfig());
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: Docker, probe: Disk(FolderOnDisk.Exists));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderFormat: "lims_ethernet", HotFolderDir: " /export/LB_706 "));

        result.Ok.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
        store.Snapshot().InstrumentRoutes["15003"].HotFolderDir.Should().Be("/export/LB_706");
    }

    [Fact]
    public async Task AFolderThatDoesNotExist_IsSaved_WithAWarning_BecauseItMayBeMisspelled()
    {
        var store = new FakeConfigStore(new AppConfig());
        var (queue, asked) = RecordingQueue();
        var sut = new SetInstrumentRouteUseCase(store, _instruments, queue, Docker, Disk(FolderOnDisk.Missing));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: "/export/LB_70"));
        await queue.WhenIdleAsync();

        result.Ok.Should().BeTrue();
        result.Warnings.Should().ContainSingle()
            .Which.Should().Contain("/export/LB_70").And.Contain("no existía").And.Contain("revisá cómo está escrita");
        store.Snapshot().InstrumentRoutes["15003"].HotFolderDir.Should().Be("/export/LB_70");
        asked.Should().Equal("15003");
    }

    [Theory]
    [InlineData("/data/salida")]
    [InlineData("/LB_706")]
    [InlineData("/exportados/LB_706")]   // "/exportados" no es "/export"
    public async Task InDocker_AFolderOutsideTheSharedOne_IsRejected(string folder)
    {
        // Al guardar la carpeta bajan ahi las muestras que esperaban: afuera de la carpeta
        // compartida quedarian adentro del contenedor, donde desde la PC no se ven.
        var store = new FakeConfigStore(new AppConfig());
        var (queue, asked) = RecordingQueue();
        var sut = new SetInstrumentRouteUseCase(store, _instruments, queue, Docker, Disk(FolderOnDisk.Exists));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: folder));
        await queue.WhenIdleAsync();

        result.Ok.Should().BeFalse();
        result.Errors.Single().Should().Contain(folder).And.Contain("adentro del contenedor de Docker").And.Contain("/export/LB_706");
        store.Snapshot().InstrumentRoutes.Should().NotContainKey("15003");
        asked.Should().BeEmpty("no se baja nada a una carpeta que no se guardo");
    }

    [Theory]
    [InlineData("/export")]
    [InlineData("/export/")]
    [InlineData("/export/LB_706/2026")]
    public async Task InDocker_TheSharedFolderAndWhatHangsFromIt_AreFine(string folder)
    {
        var store = new FakeConfigStore(new AppConfig());
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: Docker, probe: Disk(FolderOnDisk.Exists));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: folder));

        result.Ok.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task OutsideDocker_AnyFullPathIsFine()
    {
        var store = new FakeConfigStore(new AppConfig());
        var linux = Machine("linux", inDocker: false);
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: linux, probe: Disk(FolderOnDisk.Exists));

        (await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: "/mnt/lims/LB_706"))).Ok.Should().BeTrue();
    }

    [Fact]
    public async Task AFolderNameThatBelongsToAFile_IsSaved_WithAWarning()
    {
        var store = new FakeConfigStore(new AppConfig());
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: Docker, probe: Disk(FolderOnDisk.IsAFile));

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: "/export/informe.txt"));

        result.Ok.Should().BeTrue();
        result.Warnings.Should().ContainSingle().Which.Should().Contain("es un archivo, no una carpeta");
    }

    [Fact]
    public async Task OnWindows_AWindowsFolderIsFine_AndOneThatStartsWithSlashIsRejected()
    {
        var store = new FakeConfigStore(new AppConfig());
        var windows = Machine("windows", inDocker: false);
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: windows, probe: Disk(FolderOnDisk.Exists));

        var fine = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderDir: @"D:\lims\entrada"));
        var wrong = await sut.ExecuteAsync(new SetInstrumentRouteInput("05593", HotFolderDir: "/export/LB_702"));

        fine.Ok.Should().BeTrue();
        fine.Warnings.Should().BeEmpty();
        wrong.Ok.Should().BeFalse();
        wrong.Errors.Single().Should().Contain("no es una carpeta de Windows").And.Contain("letra de la unidad");
    }

    [Fact]
    public async Task WithoutAFolderInTheRequest_NothingIsChecked()
    {
        var store = StoreWithRoute();
        var probe = Disk(FolderOnDisk.Missing);
        var sut = new SetInstrumentRouteUseCase(store, _instruments, host: Docker, probe: probe);

        // se cambia solo el formato, y despues se borra la carpeta
        var onlyFormat = await sut.ExecuteAsync(new SetInstrumentRouteInput("SN1", HotFolderFormat: "csv_all"));
        var cleared = await sut.ExecuteAsync(new SetInstrumentRouteInput("SN1", HotFolderDir: ""));

        onlyFormat.Ok.Should().BeTrue();
        onlyFormat.Warnings.Should().BeEmpty();
        cleared.Ok.Should().BeTrue();
        cleared.Warnings.Should().BeEmpty();
        probe.DidNotReceiveWithAnyArgs().Look(default!);
    }

    [Fact]
    public async Task SavingARoute_AsksToBringDownTheSamplesThatWereWaitingForThatInstrument()
    {
        var store = new FakeConfigStore(new AppConfig());
        var (queue, asked) = RecordingQueue();
        var sut = new SetInstrumentRouteUseCase(store, _instruments, queue);

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderFormat: "lims_ethernet", HotFolderDir: "/export/LB_706"));
        await queue.WhenIdleAsync();

        result.Ok.Should().BeTrue();
        asked.Should().Equal("15003");
    }

    [Fact]
    public async Task ARouteThatIsRejected_DoesNotAskForAnything()
    {
        var store = new FakeConfigStore(new AppConfig());
        var (queue, asked) = RecordingQueue();
        var sut = new SetInstrumentRouteUseCase(store, _instruments, queue);

        var result = await sut.ExecuteAsync(new SetInstrumentRouteInput("15003", HotFolderFormat: "xml"));
        await queue.WhenIdleAsync();

        result.Ok.Should().BeFalse();
        asked.Should().BeEmpty();
    }

    [Fact]
    public async Task SavingTheWholeConfig_AsksForEveryInstrumentThatHasSamplesWaiting()
    {
        // al guardar la configuracion completa se puede haber cargado la carpeta de un tipo de equipo
        var samples = Substitute.For<ISampleRepository>();
        samples.CountAwaitingFolderAsync(Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, int> { ["15003"] = 2, ["23I-0256"] = 1 });
        var (queue, asked) = RecordingQueue(samples);
        var sut = new UpdateConfigUseCase(new FakeConfigStore(), Substitute.For<IListenerControl>(), queue);

        sut.Execute(new AppConfig()).Ok.Should().BeTrue();
        await queue.WhenIdleAsync();

        asked.Should().BeEquivalentTo(new[] { "15003", "23I-0256" });
    }

    private SetInstrumentRouteUseCase Route(FakeConfigStore store) => new(store, _instruments);

    private static FakeConfigStore StoreWithRoute()
    {
        var cfg = new AppConfig();
        cfg.InstrumentRoutes["SN1"] = new InstrumentRoute
        {
            HotFolderFormat = HotFolderFormat.CsvAll,
            HotFolderDir = @"D:\lims\entrada",
            Alias = "PMD del laboratorio",
            HotFolderTemplate = "plantilla-a",
        };
        return new FakeConfigStore(cfg);
    }

    [Fact]
    public async Task ChangingOnlyAlias_KeepsFormatDirAndTemplate()
    {
        var store = StoreWithRoute();

        var result = await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1", Alias: "PMD nuevo"));

        result.Ok.Should().BeTrue();
        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.Alias.Should().Be("PMD nuevo");
        route.HotFolderFormat.Should().Be(HotFolderFormat.CsvAll);
        route.HotFolderDir.Should().Be(@"D:\lims\entrada");
        route.HotFolderTemplate.Should().Be("plantilla-a");
    }

    [Fact]
    public async Task RequestWithNoFields_ChangesNothing()
    {
        var store = StoreWithRoute();

        (await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1"))).Ok.Should().BeTrue();

        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.HotFolderFormat.Should().Be(HotFolderFormat.CsvAll);
        route.HotFolderDir.Should().Be(@"D:\lims\entrada");
        route.Alias.Should().Be("PMD del laboratorio");
    }

    [Fact]
    public async Task EmptyText_ClearsThatField()
    {
        var store = StoreWithRoute();

        await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1", HotFolderDir: "", HotFolderFormat: ""));

        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.HotFolderDir.Should().BeNull();
        route.HotFolderFormat.Should().BeNull();
        route.Alias.Should().Be("PMD del laboratorio");
    }

    [Fact]
    public async Task NewSerial_CreatesRoute()
    {
        var store = new FakeConfigStore();

        await Route(store).ExecuteAsync(
            new SetInstrumentRouteInput("SN9", HotFolderFormat: "lims_ethernet", HotFolderDir: @"D:\salida"));

        var route = store.Snapshot().InstrumentRoutes["SN9"];
        route.HotFolderFormat.Should().Be(HotFolderFormat.LimsEthernet);
        route.HotFolderDir.Should().Be(@"D:\salida");
    }

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\windows\System32")]
    [InlineData(@"C:\")]
    [InlineData(@"D:\datos\..\..\Windows")]
    public async Task UnsafeFolder_IsRejectedAndNothingIsSaved(string dir)
    {
        var store = StoreWithRoute();

        var result = await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1", HotFolderDir: dir));

        result.Ok.Should().BeFalse();
        store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public async Task UnknownFormat_IsRejected()
    {
        var store = StoreWithRoute();

        var result = await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1", HotFolderFormat: "xml"));

        result.Ok.Should().BeFalse();
        store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public async Task AliasOfAnInstrumentInTheCatalog_GoesToTheCatalog_NotToTheRoute()
    {
        var store = StoreWithRoute();
        var known = PacCollector.Domain.Entities.Instrument.NewDiscovered(
            PacCollector.Domain.ValueObjects.AnalyzerSerial.Create("SN1"), "OptiPMD", null, DateTimeOffset.UtcNow);
        _instruments.FindBySerialAsync("SN1", Arg.Any<CancellationToken>()).Returns(known);

        await Route(store).ExecuteAsync(new SetInstrumentRouteInput("SN1", Alias: "PMD nuevo"));

        await _instruments.Received(1).UpdateAliasAsync("SN1", "PMD nuevo", Arg.Any<CancellationToken>());
        store.Snapshot().InstrumentRoutes["SN1"].Alias.Should().BeNull("hay un solo alias por equipo: el del catalogo");
    }
}
