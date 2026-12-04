using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using PacCollector.Application.Dtos;
using PacCollector.Application.UseCases;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.UseCases;

public class UploadPluginUseCaseTests
{
    private readonly IPluginSpecValidator _validator = Substitute.For<IPluginSpecValidator>();
    private readonly IPluginStorage _storage = Substitute.For<IPluginStorage>();
    private readonly IPluginRegistry _registry = Substitute.For<IPluginRegistry>();
    private readonly PluginSaveReceipt _receipt = new(PluginKind.Lims, "nuevo", ReplacedPrevious: false, BackupToken: null);

    public UploadPluginUseCaseTests()
    {
        _registry.List().Returns(Array.Empty<PluginInfo>());
        _validator.Validate(PluginKind.Lims, "{}").Returns(PluginSpecValidation.Pass("nuevo", "{ }"));
        _storage.Save(PluginKind.Lims, "nuevo", "{ }").Returns(_receipt);
    }

    private UploadPluginUseCase Sut() => new(_validator, _storage, _registry, new PluginChangeGate());

    [Fact]
    public void InvalidSpec_ReturnsInvalid_AndTouchesNothing()
    {
        _validator.Validate(PluginKind.Lims, "x").Returns(PluginSpecValidation.Fail("JSON invalido"));

        var result = Sut().Execute(PluginKind.Lims, "x");

        result.Outcome.Should().Be(PluginChangeOutcome.Invalid);
        result.Errors.Should().Contain("JSON invalido");
        _storage.DidNotReceiveWithAnyArgs().Save(default, default!, default!);
        _registry.DidNotReceive().Reload();
    }

    [Fact]
    public void ValidSpec_IsSavedReloadedAndReportedOk()
    {
        _registry.AllPluginIds().Returns(new[] { "nuevo" });

        var result = Sut().Execute(PluginKind.Lims, "{}");

        result.Outcome.Should().Be(PluginChangeOutcome.Ok);
        result.PluginId.Should().Be("nuevo");
        Received.InOrder(() =>
        {
            _storage.Save(PluginKind.Lims, "nuevo", "{ }");
            _registry.Reload();
        });
        _storage.DidNotReceiveWithAnyArgs().Undo(default!);
    }

    [Fact]
    public void SaveFails_ReturnsFailed_NotInvalid()
    {
        _storage.Save(PluginKind.Lims, "nuevo", "{ }").Throws(new IOException("disco lleno"));

        var result = Sut().Execute(PluginKind.Lims, "{}");

        result.Outcome.Should().Be(PluginChangeOutcome.Failed);
        _registry.DidNotReceive().Reload();
    }

    [Fact]
    public void ReloadFails_UndoesTheSave_AndReturnsFailed()
    {
        _registry.When(r => r.Reload()).Do(_ => throw new InvalidOperationException("spec rota"));

        var result = Sut().Execute(PluginKind.Lims, "{}");

        result.Outcome.Should().Be(PluginChangeOutcome.Failed);
        _storage.Received(1).Undo(_receipt);
    }

    [Fact]
    public void PluginNotActiveAfterReload_UndoesTheSave_AndReturnsInvalid()
    {
        _registry.AllPluginIds().Returns(new[] { "otro" });

        var result = Sut().Execute(PluginKind.Lims, "{}");

        result.Outcome.Should().Be(PluginChangeOutcome.Invalid);
        _storage.Received(1).Undo(_receipt);
    }
}

public class DeletePluginUseCaseTests
{
    private readonly IPluginStorage _storage = Substitute.For<IPluginStorage>();
    private readonly IPluginRegistry _registry = Substitute.For<IPluginRegistry>();

    public DeletePluginUseCaseTests() => _registry.List().Returns(Array.Empty<PluginInfo>());

    private DeletePluginUseCase Sut() => new(_storage, _registry, new PluginChangeGate());

    [Fact]
    public void PluginNotAddedByUser_ReturnsNotFound()
    {
        _storage.Exists(PluginKind.Lims, "optipmd-builtin").Returns(false);

        var result = Sut().Execute(PluginKind.Lims, "optipmd-builtin");

        result.Outcome.Should().Be(PluginChangeOutcome.NotFound);
        _storage.DidNotReceiveWithAnyArgs().Delete(default, default!);
    }

    [Fact]
    public void ExistingPlugin_IsDeletedAndReloaded()
    {
        _storage.Exists(PluginKind.Print, "mio").Returns(true);

        var result = Sut().Execute(PluginKind.Print, "mio");

        result.Outcome.Should().Be(PluginChangeOutcome.Ok);
        Received.InOrder(() =>
        {
            _storage.Delete(PluginKind.Print, "mio");
            _registry.Reload();
        });
    }

    [Fact]
    public void DiskError_ReturnsFailed_NotNotFound()
    {
        _storage.Exists(PluginKind.Lims, "mio").Returns(true);
        _storage.When(s => s.Delete(PluginKind.Lims, "mio")).Do(_ => throw new IOException("archivo en uso"));

        Sut().Execute(PluginKind.Lims, "mio").Outcome.Should().Be(PluginChangeOutcome.Failed);
    }
}

public class ReloadAndEnablePluginUseCaseTests
{
    [Fact]
    public void ReloadFailure_ReportsTheReason()
    {
        var registry = Substitute.For<IPluginRegistry>();
        registry.List().Returns(Array.Empty<PluginInfo>());
        registry.When(r => r.Reload()).Do(_ => throw new InvalidOperationException("spec rota"));

        var result = new ReloadPluginsUseCase(registry, new PluginChangeGate()).Execute();

        result.Outcome.Should().Be(PluginChangeOutcome.Failed);
        result.Errors.Should().Contain(e => e.Contains("spec rota"));
    }

    [Fact]
    public void SetEnabled_UnknownId_ReturnsFalse_AndDoesNotCallRegistry()
    {
        var registry = Substitute.For<IPluginRegistry>();
        registry.AllPluginIds().Returns(new[] { "a" });
        var store = new FakeConfigStore();

        new SetPluginEnabledUseCase(registry, store).Execute("b", true).Should().BeFalse();
        registry.DidNotReceiveWithAnyArgs().SetEnabled(default!, default);

        new SetPluginEnabledUseCase(registry, store).Execute("a", false).Should().BeTrue();
        registry.Received(1).SetEnabled("a", false);
    }

    [Fact]
    public void DisabledPlugin_IsRemembered_AndRestoredAfterARestart()
    {
        var registry = Substitute.For<IPluginRegistry>();
        registry.AllPluginIds().Returns(new[] { "a", "b" });
        var store = new FakeConfigStore();

        new SetPluginEnabledUseCase(registry, store).Execute("a", false);
        new SetPluginEnabledUseCase(registry, store).Execute("a", false);   // dos veces no lo duplica
        store.Snapshot().DisabledPlugins.Should().Equal("a");

        // "reinicio": otro registro, la misma configuracion guardada
        var afterRestart = Substitute.For<IPluginRegistry>();
        new RestorePluginStateUseCase(afterRestart, store).Execute();
        afterRestart.Received(1).SetEnabled("a", false);

        new SetPluginEnabledUseCase(registry, store).Execute("a", true);
        store.Snapshot().DisabledPlugins.Should().BeEmpty();
    }
}
