using PacCollector.Domain.Entities;

namespace PacCollector.Domain.Ports;

public interface IPluginRegistry
{
    // el interprete habilitado para ese tipo de equipo, o null si no hay
    IMessageInterpreter? FindForType(string analyzerType);

    // los interpretes de impresion habilitados que reconocen ese informe como
    // suyo, en orden de preferencia. Vacio si ninguno lo reconoce.
    IReadOnlyList<IPrintInterpreter> FindPrintCandidates(ReadOnlyMemory<byte> raw);

    IReadOnlyList<PluginInfo> List();

    // un registro por tipo de equipo conocido (de red, de impresion o por consulta),
    // con como mostrar sus muestras
    IReadOnlyList<InstrumentTypeDescription> DescribeTypes();
    void SetEnabled(string id, bool enabled);

    // vuelve a leer los plugins desde su origen y reemplaza los activos.
    // Conserva el estado habilitado de los que siguen existiendo. Si la lectura
    // falla, lanza la excepcion y deja los plugins activos como estaban.
    void Reload();

    // identificadores de todos los plugins activos (de red y de impresion)
    IReadOnlyCollection<string> AllPluginIds();

    // por donde recibe el plugin con ese identificador ("lims", "print" o "poll"); null si no existe
    string? KindOf(string pluginId);

    // problemas encontrados en la ultima carga que no impidieron arrancar
    // (por ejemplo, dos plugins para el mismo tipo de equipo)
    IReadOnlyList<string> LoadWarnings { get; }
}
