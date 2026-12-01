using PacCollector.Application.Services;
using PacCollector.Domain.Errors;

namespace PacCollector.Application.UseCases;

// que paso con un informe que llego por impresion
public enum PrintReceiveOutcome
{
    SampleSaved,   // se guardo una muestra nueva
    Kept,          // el informe quedo guardado, pero no dio una muestra nueva (repetido, sin plugin, no se pudo interpretar)
    NotStored,     // el informe NO se pudo guardar: hay que rechazarlo para que el equipo lo reenvie
}

// un equipo mando un informe a imprimir. Quien lo recibio pregunta aca que paso,
// ANTES de contestarle al equipo: solo se le confirma si el informe quedo guardado.
public sealed class ReceivePrintUseCase
{
    private readonly SampleProcessingService _processing;

    public ReceivePrintUseCase(SampleProcessingService processing) => _processing = processing;

    public async Task<PrintReceiveOutcome> ExecuteAsync(
        ReadOnlyMemory<byte> raw,
        string? sourceIp,
        CancellationToken ct = default)
    {
        try
        {
            return await _processing.ProcessPrintMessageAsync(raw, sourceIp, ct)
                ? PrintReceiveOutcome.SampleSaved
                : PrintReceiveOutcome.Kept;
        }
        catch (MessageNotStoredException)
        {
            return PrintReceiveOutcome.NotStored;
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException)
        {
            // fallo despues de guardar el original (no se pudo interpretar, o no se pudo
            // guardar la muestra): el informe esta en la base con el motivo
            return PrintReceiveOutcome.Kept;
        }
    }
}
