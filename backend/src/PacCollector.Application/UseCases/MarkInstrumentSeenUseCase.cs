using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// Un equipo dio señales de vida desde una direccion: abrio una conexion con el
// programa, aunque despues no haya mandado nada. El OptiFuel, por ejemplo, abre
// una conexion vacia cada pocos segundos para comprobar que el colector esta.
// Eso tambien cuenta para el "en linea"; antes solo contaba el aviso por UDP.
//
// Se reconoce al equipo por su ultima direccion. Si la direccion es una
// compartida (en Docker Desktop todos los equipos llegan desde la misma
// direccion interna), no dice de que equipo se trata y no se marca a ninguno.
public sealed class MarkInstrumentSeenUseCase
{
    private readonly IInstrumentRepository _instruments;
    private readonly IEventBus _events;
    private readonly TimeProvider _time;
    private readonly IHostInfo _host;

    public MarkInstrumentSeenUseCase(IInstrumentRepository instruments, IEventBus events, TimeProvider time, IHostInfo host)
    {
        _instruments = instruments;
        _events = events;
        _time = time;
        _host = host;
    }

    // devuelve a cuantos equipos del catalogo se les anoto el contacto
    public async Task<int> ExecuteAsync(string? ip, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ip) || _host.IsSharedSourceAddress(ip)) return 0;
        try
        {
            return await _instruments.TouchByIpAsync(ip, _time.GetUtcNow(), ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
        {
            // si la base falla no se corta la conexion con el equipo
            _events.Publish(new DomainEvent.PersistenceFailed("touch_instrument", null, null, e.Message));
            return 0;
        }
    }
}
