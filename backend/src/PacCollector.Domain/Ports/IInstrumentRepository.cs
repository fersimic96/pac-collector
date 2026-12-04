using PacCollector.Domain.Entities;

namespace PacCollector.Domain.Ports;

// el catalogo de equipos: los que se dieron de alta a mano y los que el programa
// descubrio porque mandaron algo
public interface IInstrumentRepository
{
    // crea el equipo o actualiza sus datos de contacto (ultima direccion, ultima vez visto)
    Task UpsertOnContactAsync(Instrument instrument, CancellationToken ct = default);

    Task<Instrument?> FindBySerialAsync(string serial, CancellationToken ct = default);

    Task UpdateAliasAsync(string serial, string? alias, CancellationToken ct = default);

    Task<IReadOnlyList<Instrument>> ListAllAsync(CancellationToken ct = default);

    Task IncrementSampleCountAsync(string serial, CancellationToken ct = default);

    // guarda todos los datos de catalogo del equipo (tipo, alias, habilitado,
    // conexion, notas). Lo crea si no existe.
    Task SaveAsync(Instrument instrument, CancellationToken ct = default);

    // pone en el equipo la cantidad de muestras suyas que hay guardadas. Se usa
    // cuando una muestra cambia de equipo al volver a interpretarla.
    Task RecountSamplesAsync(string serial, CancellationToken ct = default);

    // saca un equipo del catalogo. No borra sus muestras.
    Task DeleteAsync(string serial, CancellationToken ct = default);

    // actualiza "ultima vez visto" de los equipos cuya ultima direccion es esa.
    // Devuelve cuantos equipos toco.
    Task<int> TouchByIpAsync(string ip, DateTimeOffset now, CancellationToken ct = default);
}
