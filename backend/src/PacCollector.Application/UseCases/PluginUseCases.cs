using PacCollector.Application.Dtos;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// candado compartido por subir, borrar y recargar: esos tres cambian los
// plugins activos y no pueden correr dos a la vez
public sealed class PluginChangeGate
{
    public Lock Sync { get; } = new();
}

public sealed class ListPluginsUseCase
{
    private readonly IPluginRegistry _plugins;

    public ListPluginsUseCase(IPluginRegistry plugins) => _plugins = plugins;

    public IReadOnlyList<PluginOutputDto> Execute() => _plugins.List().Select(PluginOutputDto.FromEntity).ToList();
}

public sealed class SetPluginEnabledUseCase
{
    private readonly IPluginRegistry _plugins;
    private readonly IConfigStore _config;

    public SetPluginEnabledUseCase(IPluginRegistry plugins, IConfigStore config)
    {
        _plugins = plugins;
        _config = config;
    }

    // devuelve false si no hay ningun plugin con ese id
    public bool Execute(string id, bool enabled)
    {
        if (!_plugins.AllPluginIds().Contains(id, StringComparer.Ordinal))
            return false;

        _plugins.SetEnabled(id, enabled);

        // se anota en la configuracion, para que siga asi despues de reiniciar
        _config.Update(cfg =>
        {
            cfg.DisabledPlugins.RemoveAll(p => string.Equals(p, id, StringComparison.Ordinal));
            if (!enabled) cfg.DisabledPlugins.Add(id);
        });
        return true;
    }
}

// al iniciar el programa: vuelve a deshabilitar los plugins que estaban deshabilitados
public sealed class RestorePluginStateUseCase
{
    private readonly IPluginRegistry _plugins;
    private readonly IConfigStore _config;

    public RestorePluginStateUseCase(IPluginRegistry plugins, IConfigStore config)
    {
        _plugins = plugins;
        _config = config;
    }

    public void Execute()
    {
        foreach (var id in _config.Snapshot().DisabledPlugins)
            _plugins.SetEnabled(id, false);
    }
}

// sube una especificacion de plugin. Pasos, siempre en este orden:
//   1) revisarla sin tocar nada
//   2) guardarla (si pisa una anterior, queda respaldada)
//   3) recargar los plugins activos
//   4) comprobar que el plugin nuevo quedo activo
// Si falla el paso 3 o el 4, se deshace el paso 2 y se vuelve a recargar.
public sealed class UploadPluginUseCase
{
    private readonly IPluginSpecValidator _validator;
    private readonly IPluginStorage _storage;
    private readonly IPluginRegistry _registry;
    private readonly PluginChangeGate _gate;

    public UploadPluginUseCase(
        IPluginSpecValidator validator,
        IPluginStorage storage,
        IPluginRegistry registry,
        PluginChangeGate gate)
    {
        _validator = validator;
        _storage = storage;
        _registry = registry;
        _gate = gate;
    }

    public PluginChangeResult Execute(PluginKind kind, string rawJson)
    {
        lock (_gate.Sync)
        {
            var validation = _validator.Validate(kind, rawJson);
            if (!validation.Ok)
                return Result(PluginChangeOutcome.Invalid, validation.Errors);

            var pluginId = validation.PluginId;

            // el mismo identificador en un plugin de red y en uno de impresion dejaba
            // dos plugins sin poder distinguirse
            var wanted = kind == PluginKind.Lims ? "lims" : "print";
            if (_registry.KindOf(pluginId) is { Length: > 0 } existing && existing != wanted)
                return Result(PluginChangeOutcome.Invalid, new[] { $"ya hay un plugin de otro tipo ({existing}) con el identificador {pluginId}; elegí otro" });

            PluginSaveReceipt receipt;
            try
            {
                receipt = _storage.Save(kind, pluginId, validation.NormalizedJson);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return Result(PluginChangeOutcome.Failed, new[] { $"no se pudo guardar el plugin: {e.Message}" });
            }

            try
            {
                _registry.Reload();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                UndoAndReload(receipt);
                return Result(PluginChangeOutcome.Failed, new[] { $"el plugin se guardó pero falló la recarga, se deshizo el cambio: {e.Message}" });
            }

            if (!_registry.AllPluginIds().Contains(pluginId, StringComparer.Ordinal))
            {
                UndoAndReload(receipt);
                return Result(PluginChangeOutcome.Invalid, new[] { $"el plugin {pluginId} se guardó pero no quedó activo después de recargar (revisar el formato); se deshizo el cambio" });
            }

            return new PluginChangeResult(
                PluginChangeOutcome.Ok, Array.Empty<string>(), pluginId, receipt.ReplacedPrevious, ActiveCount());
        }
    }

    private void UndoAndReload(PluginSaveReceipt receipt)
    {
        _storage.Undo(receipt);
        try { _registry.Reload(); } catch (Exception e) when (e is not OutOfMemoryException) { /* quedan los plugins que estaban activos */ }
    }

    private int ActiveCount() => _registry.List().Count;

    private PluginChangeResult Result(PluginChangeOutcome outcome, IReadOnlyList<string> errors)
        => new(outcome, errors, null, false, ActiveCount());
}

// borra un plugin agregado por el usuario y recarga. Los que vienen dentro del
// programa no se pueden borrar.
public sealed class DeletePluginUseCase
{
    private readonly IPluginStorage _storage;
    private readonly IPluginRegistry _registry;
    private readonly PluginChangeGate _gate;

    public DeletePluginUseCase(IPluginStorage storage, IPluginRegistry registry, PluginChangeGate gate)
    {
        _storage = storage;
        _registry = registry;
        _gate = gate;
    }

    public PluginChangeResult Execute(PluginKind kind, string pluginId)
    {
        lock (_gate.Sync)
        {
            if (!_storage.Exists(kind, pluginId))
            {
                return new PluginChangeResult(
                    PluginChangeOutcome.NotFound,
                    new[] { $"el plugin {pluginId} no es un override-de-disco, no se puede borrar (los embedded son built-in)" },
                    pluginId, false, _registry.List().Count);
            }

            try
            {
                _storage.Delete(kind, pluginId);
                _registry.Reload();
                return new PluginChangeResult(
                    PluginChangeOutcome.Ok, Array.Empty<string>(), pluginId, false, _registry.List().Count);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return new PluginChangeResult(
                    PluginChangeOutcome.Failed, new[] { $"falló el borrado: {e.Message}" },
                    pluginId, false, _registry.List().Count);
            }
        }
    }
}

// vuelve a leer todos los plugins desde su origen
public sealed class ReloadPluginsUseCase
{
    private readonly IPluginRegistry _registry;
    private readonly PluginChangeGate _gate;

    public ReloadPluginsUseCase(IPluginRegistry registry, PluginChangeGate gate)
    {
        _registry = registry;
        _gate = gate;
    }

    public PluginChangeResult Execute()
    {
        lock (_gate.Sync)
        {
            try
            {
                _registry.Reload();
                return new PluginChangeResult(
                    PluginChangeOutcome.Ok, Array.Empty<string>(), null, false, _registry.List().Count);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                return new PluginChangeResult(
                    PluginChangeOutcome.Failed, new[] { $"falló la recarga: {e.Message}" },
                    null, false, _registry.List().Count);
            }
        }
    }
}
