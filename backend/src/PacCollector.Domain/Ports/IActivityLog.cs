namespace PacCollector.Domain.Ports;

// una linea del registro de actividad que muestra la pantalla Logs.
// Level: "info", "ok", "warn" o "error". Detail: el detalle del error, si hubo.
public sealed record ActivityEntry(long Id, DateTimeOffset At, string Level, string Text, string? Detail);

// Las ultimas lineas de lo que hizo el programa: conexiones de los equipos,
// muestras recibidas, avisos y errores. Las guarda el backend, en memoria, para
// que la pantalla Logs no empiece vacia cada vez que se entra a ella ni dependa
// de haber estado abierta cuando paso algo. El registro completo y duradero
// sigue siendo el archivo de logs; esto es lo ultimo, para mirar rapido.
public interface IActivityLog
{
    void Add(string level, string text, string? detail = null, DateTimeOffset? at = null);

    // las lineas con numero mayor que afterId, de la mas vieja a la mas nueva.
    // Si hay mas que "limit", devuelve las ultimas.
    IReadOnlyList<ActivityEntry> ListAfter(long afterId, int limit);
}
