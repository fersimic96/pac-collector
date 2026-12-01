namespace PacCollector.Domain.ValueObjects;

// Convierte una fecha y hora que manda un equipo, SIN zona horaria, en un
// instante preciso.
//
// Los equipos informan la hora de su propio reloj, que es la hora local del
// laboratorio. Antes se la tomaba como si fuera UTC: una muestra iniciada a las
// 10:00 quedaba registrada como 10:00 UTC, que en Argentina son las 07:00.
//
// La zona es la de la maquina donde corre el programa (en Docker, la variable
// TZ), porque esta en el mismo laboratorio que los equipos.
public static class InstrumentClock
{
    // se puede fijar en los tests para que no dependan de la zona de quien los corre
    public static TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Local;

    public static DateTimeOffset ToInstant(DateTime wallClock)
    {
        var unspecified = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Zone.GetUtcOffset(unspecified));
    }
}
