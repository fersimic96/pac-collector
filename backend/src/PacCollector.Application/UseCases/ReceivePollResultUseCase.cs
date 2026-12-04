using PacCollector.Application.Services;

namespace PacCollector.Application.UseCases;

// un equipo entrego un resultado porque el programa se lo pidio (conector por
// consulta). Sigue el mismo camino que cualquier otro mensaje: se guarda el
// original, se interpreta, se guarda la muestra y se exporta.
public sealed class ReceivePollResultUseCase
{
    private readonly SampleProcessingService _processing;

    public ReceivePollResultUseCase(SampleProcessingService processing) => _processing = processing;

    // analyzerType: el tipo de equipo, que el conector conoce por el catalogo.
    // Devuelve en que quedo el resultado: guardado, repetido (ya estaba) o sin guardar.
    public Task<ProcessOutcome> ExecuteAsync(
        ReadOnlyMemory<byte> raw,
        string analyzerType,
        string? sourceIp,
        CancellationToken ct = default)
        => _processing.ProcessPollResultOutcomeAsync(raw, analyzerType, sourceIp, ct);
}
