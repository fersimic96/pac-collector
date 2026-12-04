using PacCollector.Application.Dtos;
using PacCollector.Application.Services;
using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// devuelve la configuracion actual, en la forma en que viaja a la pantalla
public sealed class GetConfigUseCase
{
    private readonly IConfigStore _config;

    public GetConfigUseCase(IConfigStore config) => _config = config;

    public AppConfigDto Execute() => AppConfigDto.FromDomain(_config.Snapshot());
}

// guarda la configuracion que edita la pantalla: general, formatos de salida y opciones
// por tipo de equipo. Las salidas por equipo (instrumentRoutes) y los plugins deshabilitados
// tienen su propia operacion y aca no se tocan. Pasos, siempre en este orden:
//   1) revisar que este completa y sea valida
//   2) guardarla
//   3) reiniciar la recepcion que estaba corriendo, si cambio algo de lo que
//      la recepcion lee solo al arrancar (direccion anunciada, puertos, tiempos)
//   4) pedir que bajen a su carpeta las muestras que la estaban esperando: aca se
//      puede haber cargado la carpeta de un tipo de equipo
public sealed class UpdateConfigUseCase
{
    private readonly IConfigStore _config;
    private readonly IListenerControl _listeners;
    private readonly FolderDeliveryQueue? _deliveries;

    public UpdateConfigUseCase(IConfigStore config, IListenerControl listeners, FolderDeliveryQueue? deliveries = null)
    {
        _config = config;
        _listeners = listeners;
        _deliveries = deliveries;
    }

    // lo que manda la pantalla. Se pasa a la forma de adentro y sigue por el camino de siempre.
    public OperationResult ExecuteFromScreen(AppConfigDto? request) => Execute(request?.ToDomain());

    public OperationResult Execute(AppConfig? newConfig)
    {
        if (newConfig is null)
            return OperationResult.Invalid("la configuración llegó vacía");

        // un "null" en el JSON deja estas secciones en null aunque el tipo diga que no pueden serlo
        var missing = new List<string>();
        if (newConfig.General is null) missing.Add("falta la sección general");
        if (newConfig.OutputFormats is null) missing.Add("falta la sección outputFormats");
        if (newConfig.Instruments is null) missing.Add("falta la sección instruments");
        if (newConfig.InstrumentRoutes is null) missing.Add("falta la sección instrumentRoutes");
        if (missing.Count > 0) return OperationResult.Invalid(missing);

        if (newConfig.Instruments!.Values.Any(v => v is null) || newConfig.InstrumentRoutes!.Values.Any(v => v is null))
            return OperationResult.Invalid("hay un equipo o una ruta con valor null");

        var errors = newConfig.Validate();
        if (errors.Count > 0) return OperationResult.Invalid(errors);

        var before = _config.Snapshot();
        // Se guarda bajo el mismo candado que los cambios parciales, y NO se pisan las dos
        // cosas que se editan por su propio camino: las salidas por equipo y los plugins
        // deshabilitados. La pantalla manda la copia que tenia al abrirse; si entre tanto
        // alguien cambio una salida o deshabilito un plugin, ese cambio se perdia.
        _config.Update(current =>
        {
            current.Version = newConfig.Version;
            current.General = newConfig.General!.Clone();
            current.OutputFormats = newConfig.OutputFormats!.Clone();
            current.Instruments = newConfig.Instruments!.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal);
        });

        var after = newConfig.General!;
        var limsChanged = !string.Equals(before.General.SelectedIp, after.SelectedIp, StringComparison.Ordinal)
            || before.General.LimsUdpPort != after.LimsUdpPort
            || before.General.LimsTcpPort != after.LimsTcpPort
            || before.General.LimsReadTimeoutMs != after.LimsReadTimeoutMs
            || before.General.MaxMessageBytes != after.MaxMessageBytes;
        if (_listeners.LimsRunning && limsChanged)
        {
            _listeners.StopLims();
            _listeners.StartLims();
        }
        var printChanged = before.General.PrintPort != after.PrintPort
            || !(before.General.PrintExtraPorts ?? new List<int>()).SequenceEqual(after.PrintExtraPorts ?? new List<int>())
            || before.General.PrintReadTimeoutMs != after.PrintReadTimeoutMs
            || before.General.PrintIdleGapMs != after.PrintIdleGapMs;
        if (_listeners.PrintRunning && printChanged)
        {
            _listeners.StopPrint();
            _listeners.StartPrint();
        }

        // la consulta a los equipos se enciende o se apaga con su opcion, y se
        // reinicia si cambiaron sus tiempos
        var pollTimesChanged = before.General.PollConnectTimeoutMs != after.PollConnectTimeoutMs
            || before.General.PollReceiveTimeoutMs != after.PollReceiveTimeoutMs
            || before.General.PollReconnectDelayMs != after.PollReconnectDelayMs;
        if (!after.PollEnabled && _listeners.PollRunning) _listeners.StopPoll();
        else if (after.PollEnabled && !_listeners.PollRunning) _listeners.StartPoll();
        else if (after.PollEnabled && pollTimesChanged) _listeners.RefreshPoll();

        // por detras: no se espera a que termine (y no lanza excepciones)
        _ = _deliveries?.RequestAllAsync();

        return OperationResult.Success();
    }
}

// cambia la ruta de exportacion de un equipo sin perder lo que ya tenia cargado:
// solo se modifican los campos que vienen en el pedido.
//
// Despues de guardar pide que bajen a esa carpeta las muestras del equipo que la
// estaban esperando: las que llegaron cuando todavia no tenia una. Eso corre por
// detras; este caso de uso contesta enseguida.
//
// Antes de guardar la carpeta revisa como esta escrita:
//   - NO la guarda, y dice por que, si no puede funcionar: esta escrita para otro
//     sistema (una carpeta de Windows cuando el programa corre en Docker), no es una
//     ruta completa, o en Docker queda afuera de la carpeta compartida con la PC. Esto
//     ultimo no es solo prolijidad: al guardar la carpeta bajan ahi las muestras que
//     esperaban, y quedarian adentro del contenedor, donde nadie las ve.
//   - si se puede usar pero hay algo para mirar (no existia, o su nombre es el de un
//     archivo), la guarda y devuelve un aviso.
public sealed class SetInstrumentRouteUseCase
{
    private readonly IConfigStore _config;
    private readonly IInstrumentRepository _instruments;
    private readonly FolderDeliveryQueue? _deliveries;
    private readonly IHostInfo? _host;
    private readonly IFolderProbe? _probe;

    public SetInstrumentRouteUseCase(
        IConfigStore config, IInstrumentRepository instruments, FolderDeliveryQueue? deliveries = null,
        IHostInfo? host = null, IFolderProbe? probe = null)
    {
        _config = config;
        _instruments = instruments;
        _deliveries = deliveries;
        _host = host;
        _probe = probe;
    }

    public async Task<OperationResult> ExecuteAsync(SetInstrumentRouteInput input, CancellationToken ct = default)
    {
        var serial = input.Serial?.Trim();
        if (string.IsNullOrEmpty(serial))
            return OperationResult.Invalid("falta el número de serie del equipo");

        HotFolderFormat? format = null;
        if (!string.IsNullOrWhiteSpace(input.HotFolderFormat))
        {
            format = ParseFormat(input.HotFolderFormat);
            if (format is null)
                return OperationResult.Invalid($"formato de exportación desconocido: {input.HotFolderFormat}");
        }

        if (!string.IsNullOrWhiteSpace(input.HotFolderDir) && FolderSafety.IsUnsafe(input.HotFolderDir))
            return OperationResult.Invalid($"la carpeta de exportación apunta a una ruta de sistema peligrosa: {input.HotFolderDir}");

        // como esta escrita la carpeta. Se mira antes de guardar: la bajada de las que
        // esperaban puede crearla, y despues ya no se sabria si existia.
        var warnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(input.HotFolderDir))
        {
            var dir = input.HotFolderDir.Trim();
            if (FolderProblem(dir) is { } problem) return OperationResult.Invalid(problem);
            warnings.AddRange(FolderWarnings(dir));
        }

        // el alias de un equipo vive en el catalogo. Si el equipo ya esta ahi, el
        // alias se guarda ahi y no en la ruta, para que haya uno solo.
        var aliasGoesToCatalog = input.Alias is not null
            && await _instruments.FindBySerialAsync(serial, ct) is not null;
        if (aliasGoesToCatalog)
            await _instruments.UpdateAliasAsync(serial, NullIfBlank(input.Alias!), ct);

        // leer, cambiar y guardar como una sola operacion: dos cambios simultaneos no se pisan
        _config.Update(cfg =>
        {
            var route = cfg.InstrumentRoutes.TryGetValue(serial, out var existing) ? existing : new InstrumentRoute();

            if (input.HotFolderFormat is not null) route.HotFolderFormat = format;
            if (input.HotFolderDir is not null) route.HotFolderDir = NullIfBlank(input.HotFolderDir);
            if (aliasGoesToCatalog) route.Alias = null;
            else if (input.Alias is not null) route.Alias = NullIfBlank(input.Alias);
            if (input.HotFolderTemplate is not null) route.HotFolderTemplate = NullIfBlank(input.HotFolderTemplate);

            cfg.InstrumentRoutes[serial] = route;
        });

        // si el equipo quedo con carpeta, bajan las que esperaban. Si todavia no la
        // tiene (se cargo solo el formato, o el alias), la bajada no encuentra a donde
        // escribir y no hace nada.
        _deliveries?.Request(serial);
        return OperationResult.Success(warnings);
    }

    // La carpeta esta escrita para otro sistema, o no es una ruta completa: asi no puede
    // funcionar nunca. Devuelve el motivo, con como hay que escribirla; null si esta bien.
    // Sin datos de la maquina (en los tests) no se revisa.
    private string? FolderProblem(string dir)
    {
        if (_host is null) return null;
        var onWindows = string.Equals(_host.OsPlatform(), "windows", StringComparison.OrdinalIgnoreCase);
        // la carpeta que el contenedor comparte con la PC; vacia si no se corre en Docker
        var shared = _host.SharedFolder() ?? string.Empty;
        var inDocker = shared.Length > 0;
        var howToWrite = inDocker
            ? $"Escribila empezando con {shared}/ (por ejemplo {shared}/LB_706): es la carpeta que Docker comparte con la PC."
            : onWindows
                ? @"Escribí la ruta completa, con la letra de la unidad (por ejemplo D:\lims\entrada)."
                : "Escribí la ruta completa, empezando con /.";
        return FolderPathRule.Check(dir, onWindows) switch
        {
            FolderPathProblem.WindowsPathOnUnix => inDocker
                ? $"\"{dir}\" es una carpeta de Windows, y el programa corre dentro de Docker, donde esa carpeta no existe. {howToWrite}"
                : $"\"{dir}\" es una carpeta de Windows, y el programa corre en Linux. {howToWrite}",
            FolderPathProblem.UnixPathOnWindows => $"\"{dir}\" no es una carpeta de Windows. {howToWrite}",
            FolderPathProblem.NotAFullPath => $"\"{dir}\" no es una ruta completa. {howToWrite}",
            // bien escrita, pero en Docker tiene que estar en la carpeta compartida con la PC
            _ when inDocker && !IsSameOrUnder(dir, shared)
                => $"\"{dir}\" queda adentro del contenedor de Docker: desde la PC no se va a ver, "
                   + $"y se pierde si el contenedor se vuelve a crear. {howToWrite}",
            _ => null,
        };
    }

    // La carpeta se puede usar, pero hay algo que conviene mirar. Se guarda igual.
    private IEnumerable<string> FolderWarnings(string dir)
    {
        switch (_probe?.Look(dir))
        {
            case FolderOnDisk.Missing:
                yield return $"La carpeta \"{dir}\" no existía. Si tenía que ser una carpeta que ya existe "
                    + "(por ejemplo, la que lee el LIMS), revisá cómo está escrita.";
                break;
            case FolderOnDisk.IsAFile:
                yield return $"\"{dir}\" es un archivo, no una carpeta: ahí no se va a poder escribir.";
                break;
        }
    }

    private static bool IsSameOrUnder(string dir, string folder)
    {
        var p = dir.TrimEnd('/');
        return p.Equals(folder, StringComparison.Ordinal) || p.StartsWith(folder + "/", StringComparison.Ordinal);
    }

    private static string? NullIfBlank(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static HotFolderFormat? ParseFormat(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "limsethernet" or "lims_ethernet" or "lims-ethernet" => HotFolderFormat.LimsEthernet,
        "csvall" or "csv_all" or "csv-all" => HotFolderFormat.CsvAll,
        "csv" => HotFolderFormat.Csv,
        _ => null,
    };
}
