namespace PacCollector.Application.Services;

// en que quedo un mensaje despues de procesarlo
public enum ProcessOutcome
{
    // se guardo una muestra nueva, o se completo o actualizo una que ya estaba
    Saved,
    // es un ensayo que ya estaba guardado, igual: no se guardo de nuevo
    AlreadyStored,
    // no quedo ninguna muestra: el mensaje no se reconocio o el equipo esta deshabilitado
    NotStored,
}
