using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// en que quedo el archivo de la carpeta destino de una muestra, y el motivo si fallo
public readonly record struct FolderDelivery(SampleFolderState State, string? Error = null);

// PASO 7 del camino de la muestra: escribir los archivos de una muestra YA GUARDADA
// y anotar como termino. Si algo falla, la muestra no se pierde: queda anotado y
// se reintenta despues.
//
// Son dos cosas separadas, cada una con su propio estado en la base:
//   - los archivos PROPIOS del programa (su carpeta de datos)        -> export_state
//   - el archivo de la CARPETA DESTINO del equipo (la que lee el LIMS) -> folder_state
// Van aparte para que una no frene a la otra, y para poder bajar a la carpeta mas
// tarde las muestras que llegaron cuando el equipo todavia no tenia una.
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

    // Las dos cosas, una detras de la otra. Devuelve true si los archivos propios
    // quedaron escritos. No lanza excepciones.
    public async Task<bool> ExportAsync(Sample sample, CancellationToken ct = default)
    {
        var written = await WriteOwnFilesAsync(sample, ct);
        await DeliverToFolderAsync(sample, ct);
        return written;
    }

    // El archivo de la carpeta destino del equipo. Anota el resultado en la muestra:
    //   escrito            -> Written
    //   el equipo no tiene carpeta -> Waiting (baja cuando se la configure)
    //   no lleva archivo   -> None
    //   fallo              -> Failed, con el motivo
    // No lanza excepciones.
    public async Task<FolderDelivery> DeliverToFolderAsync(Sample sample, CancellationToken ct = default)
    {
        FolderWriteResult result;
        try
        {
            result = await _files.WriteToFolderAsync(sample, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await TryAsync("mark_folder_failed", sample,
                () => _samples.MarkFolderStateAsync(sample.Uuid, SampleFolderState.Failed, e.Message));
            _events.Publish(new DomainEvent.PersistenceFailed(
                "write_folder", sample.Serial.AsString, sample.SampleIdentifier, e.Message));
            return new FolderDelivery(SampleFolderState.Failed, e.Message);
        }

        var state = result switch
        {
            FolderWriteResult.Written => SampleFolderState.Written,
            FolderWriteResult.NoFolder => SampleFolderState.Waiting,
            _ => SampleFolderState.None,
        };
        await TryAsync("mark_folder", sample, () => _samples.MarkFolderStateAsync(sample.Uuid, state));
        return new FolderDelivery(state);
    }

    // Los archivos propios del programa. Devuelve true si quedaron escritos. No lanza excepciones.
    public async Task<bool> WriteOwnFilesAsync(Sample sample, CancellationToken ct = default)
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
