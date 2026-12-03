using PacCollector.Application.Services;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// como termino una bajada: cuantas muestras quedaron escritas, cuantas fallaron (con
// el motivo) y cuantas siguen esperando
public sealed record FolderDeliveryResult(string Serial, int Written, int Failed, int Remaining, string? Error)
{
    public static FolderDeliveryResult Nothing(string serial) => new(serial, 0, 0, 0, null);
}

// Baja a la carpeta destino de UN equipo las muestras que la estaban esperando: las que
// llegaron cuando el equipo todavia no tenia carpeta, y las que fallaron antes.
//
// Las baja de a una, de la mas vieja a la mas nueva. Corta cuando:
//   - el equipo sigue sin carpeta (no hay nada que hacer: siguen esperando), o
//   - una falla. Las que siguen quedan esperando para el proximo intento: si la carpeta
//     no anda, no tiene sentido insistir con todas.
//
// Al terminar avisa cuantas bajo, salvo que no haya hecho nada.
public sealed class DeliverWaitingSamplesUseCase
{
    private readonly ISampleRepository _samples;
    private readonly SampleProcessingService _processing;
    private readonly IEventBus _events;

    public DeliverWaitingSamplesUseCase(ISampleRepository samples, SampleProcessingService processing, IEventBus events)
    {
        _samples = samples;
        _processing = processing;
        _events = events;
    }

    public async Task<FolderDeliveryResult> ExecuteAsync(string serial, CancellationToken ct = default)
    {
        var waiting = await _samples.ListAwaitingFolderAsync(serial, ct);
        if (waiting.Count == 0) return FolderDeliveryResult.Nothing(serial);

        var written = 0;
        var settled = 0;   // las que dejaron de esperar: escritas, o que no llevan archivo
        var failed = 0;
        string? error = null;
        foreach (var uuid in waiting)
        {
            ct.ThrowIfCancellationRequested();
            // la muestra se lee en este momento: si el equipo la reenvio con datos distintos
            // mientras esperaba, baja con los datos de ahora
            var sample = await _samples.FindByUuidAsync(uuid, ct);
            if (sample is null) { settled++; continue; }

            var delivery = await _processing.DeliverToFolderAsync(sample, ct);
            if (delivery.State == SampleFolderState.Waiting) break;   // el equipo no tiene carpeta
            if (delivery.State == SampleFolderState.Failed)
            {
                failed = 1;
                error = delivery.Error;
                break;
            }
            settled++;
            if (delivery.State == SampleFolderState.Written) written++;
        }

        var result = new FolderDeliveryResult(serial, written, failed, waiting.Count - settled, error);
        if (written > 0 || failed > 0)
            _events.Publish(new DomainEvent.FolderDeliveryFinished(serial, written, failed, result.Remaining, error));
        return result;
    }
}
