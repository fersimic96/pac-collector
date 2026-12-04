using System.Collections.Concurrent;
using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Plugins.Builtin;
using PacCollector.Infrastructure.Plugins.Print;

namespace PacCollector.Infrastructure.Plugins;

// registro central de todos los plugins de equipos. Combina:
//   - plugins LIMS JSON: uno por cada PacInstrumentSpec builtin (7 equipos)
//   - plugins print: uno por cada PrintPluginSpec cargado de JSON
// FindForType: busca un plugin no-print por AnalyzerType
// FindForPrint: itera los plugins print preguntando AcceptsPrintFormat
public sealed class PluginRegistryImpl : IPluginRegistry
{
    // lock para que Reload swap sea atomico contra lecturas de FindForType/FindForPrint/List
    private readonly Lock _gate = new();
    private List<RegisteredPlugin> _plugins;
    private List<string> _warnings = new();
    private Dictionary<string, string> _externalFiles = new(StringComparer.Ordinal);

    // override dirs guardados para que Reload() pueda releer del mismo lugar
    private string? _limsOverrideDir;
    private string? _printOverrideDir;

    public PluginRegistryImpl(IEnumerable<IInstrumentPlugin> plugins)
    {
        _plugins = plugins.Select(p => new RegisteredPlugin(p, true)).ToList();
        _warnings = FindWarnings(_plugins);
    }

    // factory recomendada: carga los specs LIMS y print desde JSON embebidos.
    // Si se pasa un override dir, los .json de disco pisan los embedded (por pluginId).
    // Esto permite agregar/cambiar equipos PAC sin tocar codigo.
    public static PluginRegistryImpl LoadBuiltin(
        string? limsPluginsOverrideDir = null,
        string? printPluginsOverrideDir = null)
    {
        var registry = new PluginRegistryImpl(LoadFromSpecs(limsPluginsOverrideDir, printPluginsOverrideDir))
        {
            _limsOverrideDir = limsPluginsOverrideDir,
            _printOverrideDir = printPluginsOverrideDir,
        };
        registry._externalFiles = registry.FindExternalFiles();
        return registry;
    }

    private static IEnumerable<IInstrumentPlugin> LoadFromSpecs(string? limsDir, string? printDir)
    {
        // Armar un plugin tambien puede fallar (una ficha que paso la revision pero trae
        // algo que el plugin no espera). Ese plugin se saltea con un aviso: los demas
        // equipos no se quedan sin funcionar por un archivo malo.
        foreach (var spec in PacInstrumentSpecLoader.LoadAll(limsDir))
            if (TryBuild(() => new PacFamilyPlugin(spec), "plugins-red") is { } plugin) yield return plugin;
        foreach (var spec in PrintPluginSpecLoader.LoadAll(printDir))
            if (TryBuild(() => new ConfigurablePrintPlugin(spec), "plugins-impresion") is { } plugin) yield return plugin;
        // el interprete del resultado de cada tipo de equipo que se consulta. Salen de los
        // protocolos de consulta registrados: sumar un equipo ahi alcanza para que figure aca.
        foreach (var protocol in PacCollector.Infrastructure.Network.Poll.PollProtocols.Builtin)
            yield return protocol.CreateInterpreter();
    }

    private static IInstrumentPlugin? TryBuild(Func<IInstrumentPlugin> build, string tag)
    {
        try
        {
            return build();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            PacCollector.Infrastructure.LoadWarnings.Report($"[{tag}] se saltea un plugin que no se pudo armar: {e.Message}");
            return null;
        }
    }

    // releere los specs desde los override dirs configurados y reemplaza el set
    // de plugins activos atomicamente. Preserva el estado enabled de plugins que
    // sobreviven al reload (matched por Id). Si el reload tira, NO toca el estado actual.
    public void Reload()
    {
        // un identificador repetido no rompe la recarga: se toma el primero
        var previousEnabled = new Dictionary<string, bool>(StringComparer.Ordinal);
        lock (_gate)
        {
            foreach (var p in _plugins) previousEnabled.TryAdd(p.Plugin.Id, p.Enabled);
        }

        // construir afuera del lock para que las lecturas no se bloqueen mientras parseamos JSON
        var fresh = LoadFromSpecs(_limsOverrideDir, _printOverrideDir)
            .Select(p => new RegisteredPlugin(p, previousEnabled.GetValueOrDefault(p.Id, defaultValue: true)))
            .ToList();

        lock (_gate)
        {
            _plugins = fresh;
            _warnings = FindWarnings(fresh);
            _externalFiles = FindExternalFiles();
        }
    }

    // identificador → nombre del archivo, para los plugins que agrego el usuario
    private Dictionary<string, string> FindExternalFiles()
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, file) in PluginSpecRules.IdsInDirectory(_limsOverrideDir, "pluginId")) files[id] = file;
        foreach (var (id, file) in PluginSpecRules.IdsInDirectory(_printOverrideDir, "id")) files[id] = file;
        return files;
    }

    private static string KindOf(IInstrumentPlugin plugin) => plugin switch
    {
        IPrintInterpreter => "print",
        IPollResultInterpreter => "poll",
        _ => "lims",
    };

    public string? KindOf(string pluginId)
    {
        lock (_gate)
        {
            var reg = _plugins.FirstOrDefault(r => string.Equals(r.Plugin.Id, pluginId, StringComparison.Ordinal));
            return reg is null ? null : KindOf(reg.Plugin);
        }
    }

    public IMessageInterpreter? FindForType(string analyzerType)
    {
        List<RegisteredPlugin> snapshot;
        lock (_gate) snapshot = _plugins;
        foreach (var reg in snapshot)
        {
            if (!reg.Enabled) continue;
            if (reg.Plugin is not IMessageInterpreter interpreter) continue;
            if (interpreter.SupportedTypes.Contains(analyzerType, StringComparer.Ordinal))
                return interpreter;
        }
        return null;
    }

    public IReadOnlyList<IPrintInterpreter> FindPrintCandidates(ReadOnlyMemory<byte> raw)
    {
        List<RegisteredPlugin> snapshot;
        lock (_gate) snapshot = _plugins;
        var candidates = new List<IPrintInterpreter>();
        foreach (var reg in snapshot)
        {
            if (!reg.Enabled) continue;
            if (reg.Plugin is IPrintInterpreter print && print.AcceptsPrintFormat(raw))
                candidates.Add(print);
        }
        return candidates;
    }

    public IReadOnlyList<string> LoadWarnings
    {
        get { lock (_gate) return _warnings; }
    }

    // dos plugins de red para el mismo tipo de equipo: se usa el primero y se deja aviso.
    // Antes se elegia "el primero que coincide" sin decir nada.
    private static List<string> FindWarnings(IEnumerable<RegisteredPlugin> plugins)
    {
        var warnings = new List<string>();
        // el mismo identificador en dos plugins: el estado habilitado y el borrado no saben a cual se refieren
        foreach (var repeated in plugins.GroupBy(r => r.Plugin.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
            warnings.Add($"el identificador {repeated.Key} está en {repeated.Count()} plugins; cada plugin tiene que tener uno propio");
        var ownerByType = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var reg in plugins)
        {
            if (reg.Plugin is not IMessageInterpreter) continue;
            foreach (var type in reg.Plugin.SupportedTypes)
            {
                if (ownerByType.TryGetValue(type, out var owner))
                    warnings.Add($"el tipo de equipo {type} tiene dos plugins: se usa {owner} y se ignora {reg.Plugin.Id}");
                else
                    ownerByType[type] = reg.Plugin.Id;
            }
        }
        return warnings;
    }

    public IReadOnlyList<PluginInfo> List()
    {
        // todos: los de red, los de impresion y el de consulta. Antes los de impresion no
        // figuraban, asi que no se podian deshabilitar desde la pantalla.
        List<RegisteredPlugin> snapshot;
        Dictionary<string, string> external;
        lock (_gate) { snapshot = _plugins; external = _externalFiles; }
        return snapshot
            .Select(r => new PluginInfo(
                Id: r.Plugin.Id,
                DisplayName: r.Plugin.DisplayName,
                Version: r.Plugin.Version,
                Vendor: r.Plugin.Vendor,
                SupportedTypes: r.Plugin.SupportedTypes,
                // de donde salio de verdad: antes todos figuraban como incluidos
                Source: external.TryGetValue(r.Plugin.Id, out var file) ? new PluginSource.External(file) : new PluginSource.Builtin(),
                Enabled: r.Enabled,
                Kind: KindOf(r.Plugin)))
            .ToList();
    }

    // un registro por tipo de equipo. Si un tipo tiene plugin de red y de impresion,
    // manda el de red y se le suman los campos que solo conoce el de impresion.
    public IReadOnlyList<InstrumentTypeDescription> DescribeTypes()
    {
        List<RegisteredPlugin> snapshot;
        lock (_gate) snapshot = _plugins;

        var byType = new Dictionary<string, InstrumentTypeDescription>(StringComparer.Ordinal);
        foreach (var plugin in snapshot.Select(r => r.Plugin).OrderBy(p => p is IMessageInterpreter ? 0 : 1))
        {
            foreach (var type in plugin.SupportedTypes)
            {
                if (!byType.TryGetValue(type, out var existing))
                {
                    byType[type] = new InstrumentTypeDescription(type, plugin.DisplayName, plugin.Presentation,
                        new Dictionary<string, PacCollector.Domain.ValueObjects.FieldMeta>(plugin.FieldDescriptions, StringComparer.Ordinal));
                    continue;
                }
                var fields = new Dictionary<string, PacCollector.Domain.ValueObjects.FieldMeta>(existing.Fields, StringComparer.Ordinal);
                foreach (var (key, meta) in plugin.FieldDescriptions) fields.TryAdd(key, meta);
                var presentation = existing.Presentation.Visualization == "none" ? plugin.Presentation : existing.Presentation;
                byType[type] = existing with { Fields = fields, Presentation = presentation };
            }
        }
        return byType.Values.OrderBy(t => t.AnalyzerType, StringComparer.Ordinal).ToList();
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            var reg = _plugins.FirstOrDefault(r => string.Equals(r.Plugin.Id, id, StringComparison.Ordinal));
            if (reg is not null) reg.Enabled = enabled;
        }
    }

    // ids de TODOS los plugins activos (LIMS y print). Lo usan los upload/reload
    // para verificar que un plugin recien subido aparecio en el registry.
    public IReadOnlyCollection<string> AllPluginIds()
    {
        lock (_gate)
            return _plugins.Select(r => r.Plugin.Id).ToList();
    }

    private sealed class RegisteredPlugin
    {
        public IInstrumentPlugin Plugin { get; }
        public bool Enabled { get; set; }
        public RegisteredPlugin(IInstrumentPlugin plugin, bool enabled)
        {
            Plugin = plugin;
            Enabled = enabled;
        }
    }
}
