using PacCollector.Domain.Ports;
using PacCollector.Infrastructure.Network;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace PacCollector.Api;

// Copia cada linea del registro (Serilog) al registro de actividad que muestra
// la pantalla Logs. Asi hay UN solo registro: lo que se ve en la pantalla es lo
// mismo que queda en el archivo, con el mismo nivel.
//
// No pasan: lo que esta por debajo de "informacion", ni la linea que se escribe
// por cada pedido de la pantalla al backend (no es actividad de los equipos).
public sealed class ActivityLogSink : ILogEventSink
{
    // marca una linea de informacion como "buena noticia" (una muestra guardada): la pantalla la pinta en verde
    public const string OkProperty = "Activity";

    private static readonly MessageTemplateTextFormatter Formatter = new("{Message:lj}");

    private readonly IActivityLog _log;

    public ActivityLogSink(IActivityLog log) => _log = log;

    public void Emit(LogEvent logEvent)
    {
        if (logEvent.Level < LogEventLevel.Information) return;
        // por debajo de "aviso" no pasan las lineas del servidor web ni la de cada pedido
        // de la pantalla: no son actividad de los equipos
        if (logEvent.Level < LogEventLevel.Warning
            && logEvent.Properties.TryGetValue("SourceContext", out var source)
            && (source.ToString().Contains("RequestLogging", StringComparison.Ordinal)
                || source.ToString().Trim('"').StartsWith("Microsoft.", StringComparison.Ordinal)))
            return;

        var level = logEvent.Level switch
        {
            >= LogEventLevel.Error => "error",
            LogEventLevel.Warning => "warn",
            _ => logEvent.Properties.ContainsKey(OkProperty) ? "ok" : "info",
        };

        using var text = new StringWriter();
        Formatter.Format(logEvent, text);
        var detail = logEvent.Exception is { } ex ? $"{ex.GetType().Name}: {ex.Message}" : null;
        _log.Add(level, text.ToString(), detail, logEvent.Timestamp);
    }
}

// Con que nivel se anota cada pedido de la pantalla al backend.
public static class RequestLogLevel
{
    //   - un pedido que la pantalla CANCELO no es una falla y no se escribe. Pasa todo el
    //     tiempo: al cambiar de pantalla, o cuando una busqueda nueva reemplaza a la
    //     anterior. Antes quedaba anotado como error, con una linea roja en Logs.
    //   - una lectura que sale bien tampoco se escribe: la pantalla hace varias cada
    //     pocos segundos y llenaban el registro.
    //   - lo que falla se anota como error, y los cambios (POST, PUT...) como informacion.
    public static LogEventLevel For(HttpContext ctx, Exception? ex)
    {
        if (ex is OperationCanceledException && ctx.RequestAborted.IsCancellationRequested) return LogEventLevel.Debug;
        if (ex is not null || ctx.Response.StatusCode >= 500) return LogEventLevel.Error;
        if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Response.StatusCode < 400) return LogEventLevel.Debug;
        return LogEventLevel.Information;
    }
}

public static class ActivityLogging
{
    // el registro de red, con su nivel. "Debug" (lo que se repite todo el tiempo) no se
    // escribe: el nivel minimo del registro es "informacion".
    public static void WriteNet(string message, NetLogLevel level)
        => Log.Write(ToSerilog(level), "[net] {Message}", message);

    public static LogEventLevel ToSerilog(NetLogLevel level) => level switch
    {
        NetLogLevel.Debug => LogEventLevel.Debug,
        NetLogLevel.Warn => LogEventLevel.Warning,
        NetLogLevel.Error => LogEventLevel.Error,
        _ => LogEventLevel.Information,
    };

    // Deja en el registro lo que le pasa a cada mensaje de un equipo. Antes los
    // fallos de guardado y de interpretacion solo salian como aviso a la pantalla:
    // si no habia nadie mirando, no quedaba rastro.
    public static void StartEventLog(IEventSubscriber events, CancellationToken stopping)
    {
        // la suscripcion se abre ya, antes de empezar a recibir: no se pierde ningun aviso
        var subscription = events.Subscribe(out var reader);
        _ = Task.Run(async () =>
        {
            try
            {
                await foreach (var evt in reader.ReadAllAsync(stopping)) Write(evt);
            }
            catch (OperationCanceledException) { /* el programa se esta cerrando */ }
            finally { subscription.Dispose(); }
        }, CancellationToken.None);
    }

    // logger: a que registro escribir; sin indicar, al general del programa
    public static void Write(DomainEvent evt, Serilog.ILogger? logger = null)
    {
        var log = logger ?? Log.Logger;
        var good = log.ForContext(ActivityLogSink.OkProperty, "ok");
        switch (evt)
        {
            case DomainEvent.SampleReceived e:
                good.Information("Muestra {SampleId} del equipo {Serial}: guardada", e.SampleIdentifier, e.Serial);
                break;
            case DomainEvent.InstrumentDiscovered e:
                good.Information("Equipo nuevo en el catálogo: {Serial} ({AnalyzerType})", e.Serial, e.AnalyzerType);
                break;
            case DomainEvent.SampleDuplicateSkipped e:
                log.Information("Muestra {SampleId} del equipo {Serial}: repetida, ya estaba guardada", e.SampleIdentifier, e.Serial);
                break;
            case DomainEvent.SampleUpdated e:
                log.Warning("Muestra {SampleId} del equipo {Serial}: el equipo la volvió a mandar con datos distintos. Se actualizó lo guardado y no se volvió a exportar", e.SampleIdentifier, e.Serial);
                break;
            case DomainEvent.FolderDeliveryFinished e when e.Failed > 0:
                log.Warning("Carpeta destino del equipo {Serial}: se bajaron {Written} muestras que esperaban y se cortó por una falla: {Error}. Siguen esperando {Remaining}",
                    e.Serial, e.Written, e.Error ?? "sin detalle", e.Remaining);
                break;
            case DomainEvent.FolderDeliveryFinished e:
                good.Information("Carpeta destino del equipo {Serial}: se bajaron {Written} muestras que esperaban", e.Serial, e.Written);
                break;
            case DomainEvent.UnknownPayloadReceived e:
                log.Warning("Mensaje no reconocido ({AnalyzerType}, {Bytes} bytes) desde {SourceIp}: {Reason}. Quedó guardado como mensaje original",
                    e.AnalyzerType ?? "sin tipo de equipo", e.Bytes, e.SourceIp ?? "?", e.Reason);
                break;
            case DomainEvent.PluginParseFailed e:
                log.Error("No se pudo interpretar un mensaje ({AnalyzerType}): {Reason}. Quedó guardado como mensaje original",
                    e.AnalyzerType, e.Reason);
                break;
            case DomainEvent.PersistenceFailed e:
                log.Error("Falló un guardado ({Stage}){Where}: {Reason}", e.Stage,
                    e.Serial is null ? "" : $", equipo {e.Serial}, muestra {e.SampleIdentifier}", e.Reason);
                break;
            // el aviso periodico de cada equipo no se registra: llega cada pocos segundos
        }
    }
}
