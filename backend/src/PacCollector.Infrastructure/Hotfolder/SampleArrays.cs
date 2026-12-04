using PacCollector.Domain.Entities;
using PacCollector.Domain.Errors;
using PacCollector.Infrastructure.Network.Poll;

namespace PacCollector.Infrastructure.Hotfolder;

// Las listas de valores que un equipo manda ademas de sus datos sueltos: las curvas
// del OptiDist (temperatura corregida, evaporada, calentador, caudal) y los
// resultados de sus especificaciones.
//
// No se guardan con la muestra. Estan en el mensaje original del equipo, que si se
// guarda entero, y se leen de ahi cuando una plantilla las pide. Por eso sirven
// tambien para las muestras recibidas antes de este cambio.
//
// Hoy solo el OptiDist las tiene. Un equipo que no las tiene devuelve una lista vacia.
public static class SampleArrays
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<double?>> None
        = new Dictionary<string, IReadOnlyList<double?>>(StringComparer.Ordinal);

    public static IReadOnlyDictionary<string, IReadOnlyList<double?>> Of(Sample sample)
    {
        // el informe impreso del OptiDist tambien es de tipo "OptiDist", pero no es XML
        if (!string.Equals(sample.AnalyzerType, OptiDistProtocol.AnalyzerType, StringComparison.OrdinalIgnoreCase)) return None;
        if (!string.Equals(sample.RawFormat, "xml", StringComparison.OrdinalIgnoreCase)) return None;

        try
        {
            return OptiDistProtocol.ReadArrays(sample.RawJson);
        }
        catch (MalformedMessageException)
        {
            // un mensaje que no se puede leer no impide escribir el resto del archivo
            return None;
        }
    }
}
