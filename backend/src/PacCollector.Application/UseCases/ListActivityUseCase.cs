using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// las ultimas lineas del registro de actividad, para la pantalla Logs.
// afterId: el numero de la ultima linea que la pantalla ya tiene (0 = ninguna).
public sealed class ListActivityUseCase
{
    private const int MaxLines = 1000;

    private readonly IActivityLog _log;

    public ListActivityUseCase(IActivityLog log) => _log = log;

    public IReadOnlyList<ActivityEntry> Execute(long afterId = 0, int limit = 500)
        => _log.ListAfter(Math.Max(0, afterId), Math.Clamp(limit, 1, MaxLines));
}
