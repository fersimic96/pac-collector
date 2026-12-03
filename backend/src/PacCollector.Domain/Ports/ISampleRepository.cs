using PacCollector.Domain.Entities;

namespace PacCollector.Domain.Ports;

// por que columna se ordena una busqueda de muestras
public enum SampleSort
{
    ReceivedAt,
    Serial,
    AnalyzerType,
    SampleIdentifier,
    Operator,
    Program,
}

// Serial, Program y Operator buscan por "contiene", sin distinguir mayusculas:
// "21" encuentra el equipo 2125. AnalyzerType es exacto.
public sealed record SampleQueryFilters(
    string? Serial = null,
    string? Program = null,
    string? Operator = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    string? AnalyzerType = null,
    SampleSort SortBy = SampleSort.ReceivedAt,
    bool Descending = true);

// en que quedo la escritura de los archivos de exportacion de una muestra
public enum SampleExportState
{
    Pending,   // guardada, todavia sin exportar
    Exported,  // archivos escritos
    Failed,    // se intento y fallo; se puede reintentar
}

// En que quedo el archivo de la CARPETA DESTINO de una muestra: la carpeta que se le
// configura a cada equipo y de donde lo levanta el LIMS. Va aparte de SampleExportState,
// que habla de los archivos propios del programa.
public enum SampleFolderState
{
    None,     // no lleva archivo en la carpeta destino, o es anterior a que esto se anotara
    Waiting,  // todavia no bajo: el equipo no tenia carpeta cuando llego. Baja cuando se la configure
    Written,  // el archivo quedo en la carpeta
    Failed,   // se intento y fallo. Se reintenta al arrancar y al cambiar la carpeta
}

public interface ISampleRepository
{
    // guarda la muestra de forma duradera, en estado Pending y con la carpeta destino
    // en Waiting (todavia no se intento). Cuando este metodo termina sin error, la
    // muestra ya no se pierde aunque se corte la luz.
    Task SaveReceivedSampleAsync(Sample sample, CancellationToken ct = default);

    Task<Sample?> FindByUuidAsync(string uuid, CancellationToken ct = default);

    // true si ya hay una muestra de ese equipo con ese identificador y ese inicio de ensayo
    Task<bool> ExistsForRunAsync(
        string serial,
        string sampleIdentifier,
        DateTimeOffset startAt,
        CancellationToken ct = default);

    // la muestra guardada de ese equipo con ese identificador y ese inicio de ensayo,
    // o null. Con exceptUuid no se cuenta esa muestra (para buscarle una gemela).
    Task<Sample?> FindForRunAsync(
        string serial,
        string sampleIdentifier,
        DateTimeOffset startAt,
        string? exceptUuid = null,
        CancellationToken ct = default);

    // reemplaza los datos de una muestra ya guardada (la misma uuid). No cambia
    // cuando se recibio ni en que quedo su exportacion.
    Task ReplaceAsync(Sample sample, CancellationToken ct = default);

    // true si ya hay una muestra de ese equipo nacida de un mensaje identico
    Task<bool> ExistsWithContentAsync(
        string serial,
        string contentHash,
        CancellationToken ct = default);

    Task<IReadOnlyList<Sample>> ListPaginatedAsync(
        SampleQueryFilters filters,
        uint offset,
        uint limit,
        CancellationToken ct = default);

    Task<ulong> CountAsync(SampleQueryFilters filters, CancellationToken ct = default);
    Task<ulong> CountReceivedSinceAsync(DateTimeOffset since, CancellationToken ct = default);

    Task MarkExportedAsync(string uuid, CancellationToken ct = default);
    Task MarkExportFailedAsync(string uuid, string reason, CancellationToken ct = default);

    // muestras guardadas cuyos archivos todavia no se escribieron (Pending o Failed),
    // de la mas vieja a la mas nueva
    Task<IReadOnlyList<Sample>> ListNotExportedAsync(uint limit, CancellationToken ct = default);

    // anota en que quedo el archivo de la carpeta destino de una muestra. "error" es el
    // motivo, cuando el estado es Failed.
    Task MarkFolderStateAsync(string uuid, SampleFolderState state, string? error = null, CancellationToken ct = default);

    // las uuid de las muestras de ese equipo que todavia tienen que bajar a su carpeta
    // destino (Waiting o Failed), de la mas vieja a la mas nueva
    Task<IReadOnlyList<string>> ListAwaitingFolderAsync(string serial, CancellationToken ct = default);

    // cuantas muestras tienen que bajar todavia a su carpeta destino, por numero de
    // serie. Solo figuran los equipos que tienen alguna.
    Task<IReadOnlyDictionary<string, int>> CountAwaitingFolderAsync(CancellationToken ct = default);
}
