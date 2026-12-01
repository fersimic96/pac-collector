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
}

// interpreta un mensaje que el equipo mando por red (el JSON de LIMS Ethernet).
// Se lo elige por el tipo de equipo que declara el mensaje.
public interface IMessageInterpreter : IInstrumentPlugin
{
    Sample ParseMessage(
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        DateTimeOffset receivedAt);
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
