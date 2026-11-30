using PacCollector.Domain.Entities;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Ports;

// Un plugin describe un tipo de equipo. Esta interfaz tiene solo los datos
// comunes; lo que el plugin sabe HACER esta en las dos interfaces de abajo.
//
// Como se CONECTA el equipo (por red, por impresion) no es asunto del plugin:
// eso lo resuelve el conector, que entrega el mensaje ya recibido.
public interface IInstrumentPlugin
{
    string Id { get; }
    string DisplayName { get; }
    string Version { get; }
    string Vendor { get; }
    IReadOnlyList<string> SupportedTypes { get; }
    IReadOnlyDictionary<string, FieldMeta> FieldDescriptions { get; }

    // como mostrar las muestras de este tipo de equipo
    InstrumentTypePresentation Presentation { get; }
}

// Como mostrar las muestras de un tipo de equipo. Lo declara la especificacion
// del plugin; las pantallas no tienen esta informacion escrita por su cuenta.
public sealed record InstrumentTypePresentation(
    // "distillation" (curva), "scalar" (un valor), "dual" (dos valores), "composition" (lista) o "none"
    string Visualization,
    // nombres posibles del campo del resultado principal, en orden de preferencia
    // (el mismo dato puede llamarse distinto segun llegue por red o por impresion)
    IReadOnlyList<string> PrimaryKeys,
    string PrimaryLabel,
    string PrimaryUnit)
{
    public static readonly InstrumentTypePresentation None = new("none", Array.Empty<string>(), "", "");
    public static readonly InstrumentTypePresentation Distillation = new("distillation", Array.Empty<string>(), "", "");
}

// la descripcion completa de un tipo de equipo, para la pantalla
public sealed record InstrumentTypeDescription(
    string AnalyzerType,
    string DisplayName,
    InstrumentTypePresentation Presentation,
    IReadOnlyDictionary<string, FieldMeta> Fields);

// interpreta un mensaje que el equipo mando por red (el JSON de LIMS Ethernet).
// Se lo elige por el tipo de equipo que declara el mensaje.
public interface IMessageInterpreter : IInstrumentPlugin
{
    Sample ParseMessage(
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        DateTimeOffset receivedAt);
}

// interpreta el resultado que un equipo entrega cuando el programa se lo pide (la
// conexion por consulta). Es un interprete de mensajes como cualquier otro; el
// contrato aparte solo dice por que camino llega lo que interpreta. Antes eso se
// sabia preguntando si el plugin era, en concreto, el del OptiDist.
public interface IPollResultInterpreter : IMessageInterpreter
{
}

// interpreta un informe que el equipo mando a imprimir. Como una impresion no
// declara de que equipo es, cada interprete mira el contenido y dice si es suyo.
public interface IPrintInterpreter : IInstrumentPlugin
{
    bool AcceptsPrintFormat(ReadOnlyMemory<byte> raw);

    Sample ParsePrintMessage(
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        DateTimeOffset receivedAt);
}
