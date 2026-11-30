using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// PASO 7 del camino de la muestra: escribir los archivos de exportacion de una
// muestra YA GUARDADA y anotar como termino. Si falla, la muestra no se pierde:
// queda anotado que la exportacion esta pendiente y se reintenta despues.
public sealed class SampleExporter
{
    private readonly IFileWriter _files;
    private readonly ISampleRepository _samples;
    private readonly IEventBus _events;

    public SampleExporter(IFileWriter files, ISampleRepository samples, IEventBus events)
    {
        _files = files;
        _samples = samples;
        _events = events;
    }

    // devuelve true si los archivos quedaron escritos. No lanza excepciones.
    public async Task<bool> ExportAsync(Sample sample, CancellationToken ct = default)
    {
        try
        {
            await _files.WriteSampleArtifactsAsync(sample, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await TryAsync("mark_export_failed", sample, () => _samples.MarkExportFailedAsync(sample.Uuid, e.Message));
            _events.Publish(new DomainEvent.PersistenceFailed(
                "write_artifacts", sample.Serial.AsString, sample.SampleIdentifier, e.Message));
            return false;
        }

        await TryAsync("mark_exported", sample, () => _samples.MarkExportedAsync(sample.Uuid));
        return true;
    }

    // Un paso posterior al guardado de la muestra: si falla se avisa, pero no se
    // corta el camino. Lo usan tambien los demas pasos que vienen despues de guardar.
    public async Task TryAsync(string stage, Sample sample, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _events.Publish(new DomainEvent.PersistenceFailed(
                stage, sample.Serial.AsString, sample.SampleIdentifier, e.Message));
        }
    }
}
