using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Network.Poll;

// lo que se saca de la respuesta de estado de un equipo, sea del tipo que sea
public sealed record PollStatusReading(
    // el numero de serie que informa el equipo: se compara con el del catalogo
    string SerialNumber,
    // en que esta el equipo, como texto para mostrar
    string StatusText,
    // el equipo avisa que tiene un resultado que todavia no se leyo
    bool HasNewResult);

// LO PROPIO DE UN TIPO DE EQUIPO en la conexion por consulta.
//
// Los equipos PAC que se consultan hablan todos igual: una conexion TCP, un
// pedido en XML y una respuesta en XML, envueltos en una etiqueta con el nombre
// del equipo. Eso, que es comun, lo hace el conector (PollConnector, DevicePoller
// y XmlPollClient). Lo que cambia de un equipo a otro esta aca:
//   - la etiqueta que envuelve cada mensaje
//   - el texto de los dos pedidos
//   - donde viene el numero de serie y como avisa que hay un resultado nuevo
//   - como se convierte el resultado en una muestra
//
// Para sumar un equipo nuevo por consulta alcanza con escribir su ficha en JSON
// (ver PollSpec y Network/Poll/Specs/optiflash.json). Solo si el equipo manda algo
// que una ficha no puede describir, como las curvas del OptiDist, se escribe una
// clase como OptiDistPollProtocol. El conector no se toca en ningun caso.
public interface IPollProtocol
{
    // el tipo de equipo del catalogo al que sirve: "OptiDist"
    string AnalyzerType { get; }

    // la etiqueta que envuelve cada mensaje: con "OptiDist", la respuesta termina en </OptiDist>
    string RootTag { get; }

    // los DOS pedidos que se le mandan al equipo. Tienen que ser de lectura: el
    // conector rechaza un protocolo que traiga cualquier otra cosa (ver PollProtocols.EnsureReadOnly).
    string StatusRequest { get; }
    string ResultRequest { get; }

    // lee la respuesta de estado. Lanza MalformedMessageException si no se entiende.
    PollStatusReading ReadStatus(string statusXml);

    // el identificador de la muestra de un resultado, para mostrar cual fue el ultimo
    // que se leyo. Lanza MalformedMessageException si el resultado no se entiende.
    string ReadSampleId(string resultXml);

    // quien convierte el resultado en una muestra. Se registra como un plugin mas.
    IPollResultInterpreter CreateInterpreter();
}

// los protocolos de consulta que trae el programa
public static class PollProtocols
{
    // El OptiDist esta escrito en codigo (sus curvas vienen en un formato propio). Los
    // demas salen de una ficha en JSON (Network/Poll/Specs): hoy, el OptiFlash.
    public static IReadOnlyList<IPollProtocol> Builtin { get; } = new IPollProtocol[] { new OptiDistPollProtocol() }
        .Concat(PollSpecLoader.LoadBuiltin().Select(spec => (IPollProtocol)new ConfigurablePollProtocol(spec)))
        .ToArray();

    // A un equipo solo se le pregunta: "Get PollStatus" y "Get Result". Cualquier
    // otro pedido (un "Set", otro argumento) podria cambiar algo en el equipo, asi
    // que un protocolo que lo traiga no se acepta. La regla queda escrita en el
    // codigo para que valga tambien para los equipos que se agreguen despues.
    public static void EnsureReadOnly(IPollProtocol protocol)
    {
        Check(protocol, protocol.StatusRequest, "PollStatus");
        Check(protocol, protocol.ResultRequest, "Result");
    }

    private static void Check(IPollProtocol protocol, string request, string argument)
    {
        var expected = $"<{protocol.RootTag} version=\"1\"><Request><command>Get</command><argument>{argument}</argument></Request></{protocol.RootTag}>";
        var body = request.StartsWith("<?xml", StringComparison.Ordinal) && request.Contains("?>", StringComparison.Ordinal)
            ? request[(request.IndexOf("?>", StringComparison.Ordinal) + 2)..]
            : request;
        if (!string.Equals(body.Trim(), expected, StringComparison.Ordinal))
            throw new ArgumentException(
                $"el protocolo de consulta de {protocol.AnalyzerType} trae un pedido que no es \"Get {argument}\": al equipo solo se le pregunta, no se le manda nada mas");
    }
}
