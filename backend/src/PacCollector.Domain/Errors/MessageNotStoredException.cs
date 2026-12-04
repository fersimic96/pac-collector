namespace PacCollector.Domain.Errors;

// El mensaje que mando un equipo NO se pudo guardar (por ejemplo, disco lleno o
// base bloqueada). Es el unico caso en que el mensaje no queda en ningun lado:
// quien lo recibio tiene que rechazarlo, para que el equipo lo vuelva a mandar.
public sealed class MessageNotStoredException : Exception
{
    public MessageNotStoredException(string reason, Exception inner)
        : base($"no se pudo guardar el mensaje recibido: {reason}", inner)
    {
    }
}
