using PacCollector.Application.Services;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

public sealed record RetryExportsResult(int Tried, int Exported, int StillFailing);

// vuelve a intentar la exportacion de las muestras que estan guardadas pero cuyos
// archivos no se llegaron a escribir (por un corte, un disco lleno, una carpeta
// de red caida). Se corre al iniciar el programa y se puede pedir desde la API.
public sealed class RetryExportsUseCase
{
    private const uint BatchSize = 200;

    private readonly ISampleRepository _samples;
    private readonly SampleProcessingService _processing;

    public RetryExportsUseCase(ISampleRepository samples, SampleProcessingService processing)
    {
        _samples = samples;
        _processing = processing;
    }

    public async Task<RetryExportsResult> ExecuteAsync(CancellationToken ct = default)
    {
        var pending = await _samples.ListNotExportedAsync(BatchSize, ct);
        var exported = 0;
        foreach (var sample in pending)
        {
            ct.ThrowIfCancellationRequested();
            if (await _processing.ExportAsync(sample, ct)) exported++;
        }
        return new RetryExportsResult(pending.Count, exported, pending.Count - exported);
    }
}
