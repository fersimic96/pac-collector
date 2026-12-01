using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// lo que se encontro al buscar si el ensayo ya estaba guardado
public readonly record struct StoredRun(
    // ya esta guardada y no hay nada que hacer
    bool Duplicate,
    // ya esta guardada, pero incompleta, y la que llega la completa
    Sample? Incomplete,
    // ya esta guardada, y el equipo la volvio a mandar con datos distintos: hay que actualizarla
    Sample? Changed = null);

// PASO 5 del camino de la muestra: ver si ya estaba guardada.
//
// Una muestra es repetida si ya hay una del mismo equipo nacida de un mensaje
// identico, o del mismo ensayo (mismo identificador y misma hora de inicio). Si
// el equipo no informa la hora de inicio, solo vale la primera regla: dos
// ensayos distintos con el mismo identificador no se confunden.
//
// Dos casos aparte, en los que el mismo ensayo ya esta guardado pero no se descarta:
//
//   1) INCOMPLETO. La guardada es una destilacion sin curva y la que llega la trae.
//      Pasa cuando un equipo entrega el ensayo por dos caminos y llega primero el
//      informe impreso. Se devuelve la guardada, para completarla.
//
//   2) REENVIADO CON DATOS DISTINTOS. El equipo vuelve a mandar el mismo ensayo y
//      algun dato cambio (el operador corrigio algo en el equipo y lo reenvio). Se
//      devuelve la guardada, para actualizarla. Es lo que hace IRIS.
//      Solo vale si llega POR EL MISMO CAMINO que la guardada: un informe impreso
//      trae menos datos que el resultado leido por consulta, y no es un "cambio".
//      Y nunca se cambia una muestra completa por una version sin curva.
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
        if (stored is null) return new StoredRun(true, null);
        if (sample.Completes(stored)) return new StoredRun(false, stored);

        var isLessComplete = stored.Completes(sample);   // la que llega es la version sin curva
        if (!isLessComplete && SampleComparison.SamePath(stored, sample) && !SampleComparison.SameData(stored, sample))
            return new StoredRun(false, null, Changed: stored);

        return new StoredRun(true, null);
    }
}
