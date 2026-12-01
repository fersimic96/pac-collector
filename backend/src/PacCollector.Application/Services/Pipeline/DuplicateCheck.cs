using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// lo que se encontro al buscar si el ensayo ya estaba guardado
public readonly record struct StoredRun(
    // ya esta guardada y no hay nada que hacer
    bool Duplicate,
    // ya esta guardada, pero incompleta, y la que llega la completa
    Sample? Incomplete);

// PASO 5 del camino de la muestra: ver si ya estaba guardada.
//
// Una muestra es repetida si ya hay una del mismo equipo nacida de un mensaje
// identico, o del mismo ensayo (mismo identificador y misma hora de inicio). Si
// el equipo no informa la hora de inicio, solo vale la primera regla: dos
// ensayos distintos con el mismo identificador no se confunden.
//
// Un caso aparte: el mismo ensayo ya esta guardado pero INCOMPLETO (una
// destilacion sin curva) y el que llega ahora lo trae completo. Pasa cuando un
// equipo entrega el ensayo por dos caminos y llega primero el informe impreso.
// Ahi no se descarta: se devuelve la muestra guardada, para completarla.
public sealed class DuplicateCheck
{
    private readonly ISampleRepository _samples;

    public DuplicateCheck(ISampleRepository samples) => _samples = samples;

    public async Task<StoredRun> FindAsync(Sample sample, CancellationToken ct)
    {
        var serial = sample.Serial.AsString;
        if (await _samples.ExistsWithContentAsync(serial, sample.ContentHash, ct)) return new StoredRun(true, null);
        if (sample.StartAt is not { } startAt) return new StoredRun(false, null);
        if (!await _samples.ExistsForRunAsync(serial, sample.SampleIdentifier, startAt, ct)) return new StoredRun(false, null);

        var stored = await _samples.FindForRunAsync(serial, sample.SampleIdentifier, startAt, ct: ct);
        return stored is not null && sample.Completes(stored) ? new StoredRun(false, stored) : new StoredRun(true, null);
    }
}
