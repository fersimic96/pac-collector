using PacCollector.Application.Services;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

public sealed record RetryExportsResult(int Tried, int Exported, int StillFailing);

// vuelve a intentar la exportacion de las muestras que estan guardadas pero cuyos
// archivos propios no se llegaron a escribir (por un corte, un disco lleno). Se corre
// al iniciar el programa y se puede pedir desde la API.
//
// El archivo de la carpeta destino de cada equipo tiene su propio estado: aca no se
// vuelve a escribir el de las que ya bajaron. Al final se pide, por detras, la bajada
// de las que todavia esperan o fallaron.
public sealed class RetryExportsUseCase
{
    private const uint BatchSize = 200;

    private readonly ISampleRepository _samples;
    private readonly SampleProcessingService _processing;
    private readonly FolderDeliveryQueue? _deliveries;

    public RetryExportsUseCase(ISampleRepository samples, SampleProcessingService processing, FolderDeliveryQueue? deliveries = null)
    {
        _samples = samples;
        _processing = processing;
        _deliveries = deliveries;
    }

    public async Task<RetryExportsResult> ExecuteAsync(CancellationToken ct = default)
    {
        var pending = await _samples.ListNotExportedAsync(BatchSize, ct);
        var exported = 0;
        foreach (var sample in pending)
        {
            ct.ThrowIfCancellationRequested();
            if (await _processing.ExportOwnFilesAsync(sample, ct)) exported++;
        }
        // y, por detras, las muestras que todavia tienen que bajar a la carpeta de su equipo
        if (_deliveries is not null) await _deliveries.RequestAllAsync(ct);
        return new RetryExportsResult(pending.Count, exported, pending.Count - exported);
    }
}
