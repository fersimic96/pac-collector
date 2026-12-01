using FluentAssertions;
using NSubstitute;
using PacCollector.Application.Dtos;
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
    public void ChangingOnlyAlias_KeepsFormatDirAndTemplate()
    {
        var store = StoreWithRoute();

        var result = new SetInstrumentRouteUseCase(store).Execute(new SetInstrumentRouteInput("SN1", Alias: "PMD nuevo"));

        result.Ok.Should().BeTrue();
        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.Alias.Should().Be("PMD nuevo");
        route.HotFolderFormat.Should().Be(HotFolderFormat.CsvAll);
        route.HotFolderDir.Should().Be(@"D:\lims\entrada");
        route.HotFolderTemplate.Should().Be("plantilla-a");
    }

    [Fact]
    public void RequestWithNoFields_ChangesNothing()
    {
        var store = StoreWithRoute();

        new SetInstrumentRouteUseCase(store).Execute(new SetInstrumentRouteInput("SN1")).Ok.Should().BeTrue();

        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.HotFolderFormat.Should().Be(HotFolderFormat.CsvAll);
        route.HotFolderDir.Should().Be(@"D:\lims\entrada");
        route.Alias.Should().Be("PMD del laboratorio");
    }

    [Fact]
    public void EmptyText_ClearsThatField()
    {
        var store = StoreWithRoute();

        new SetInstrumentRouteUseCase(store).Execute(new SetInstrumentRouteInput("SN1", HotFolderDir: "", HotFolderFormat: ""));

        var route = store.Snapshot().InstrumentRoutes["SN1"];
        route.HotFolderDir.Should().BeNull();
        route.HotFolderFormat.Should().BeNull();
        route.Alias.Should().Be("PMD del laboratorio");
    }

    [Fact]
    public void NewSerial_CreatesRoute()
    {
        var store = new FakeConfigStore();

        new SetInstrumentRouteUseCase(store).Execute(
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
    public void UnsafeFolder_IsRejectedAndNothingIsSaved(string dir)
    {
        var store = StoreWithRoute();

        var result = new SetInstrumentRouteUseCase(store).Execute(new SetInstrumentRouteInput("SN1", HotFolderDir: dir));

        result.Ok.Should().BeFalse();
        store.ReplaceCount.Should().Be(0);
    }

    [Fact]
    public void UnknownFormat_IsRejected()
    {
        var store = StoreWithRoute();

        var result = new SetInstrumentRouteUseCase(store).Execute(new SetInstrumentRouteInput("SN1", HotFolderFormat: "xml"));

        result.Ok.Should().BeFalse();
        store.ReplaceCount.Should().Be(0);
    }
}
