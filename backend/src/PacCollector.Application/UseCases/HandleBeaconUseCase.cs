using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// un equipo mando su aviso periodico por la red. Se avisa a la pantalla y se
// anota en el catalogo que ese equipo sigue vivo: de ahi sale el "en linea".
public sealed class HandleBeaconUseCase
{
    private readonly IEventBus _events;
    private readonly IInstrumentRepository _instruments;
    private readonly TimeProvider _time;
    private readonly IHostInfo? _host;

    public HandleBeaconUseCase(IEventBus events, IInstrumentRepository instruments, TimeProvider time, IHostInfo? host = null)
    {
        _host = host;
        _events = events;
        _instruments = instruments;
        _time = time;
    }

    public async Task ExecuteAsync(string ip, CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        _events.Publish(new DomainEvent.BeaconReceived(ip, now));

        // En Docker Desktop todos los equipos llegan desde la misma direccion interna:
        // no dice cual mando el aviso. Antes un solo aviso marcaba en linea a todos.
        if (_host?.IsSharedSourceAddress(ip) == true) return;

        // el aviso no trae numero de serie: se reconoce al equipo por su ultima direccion.
        // Si la base falla no se corta la respuesta al equipo.
        try
        {
            await _instruments.TouchByIpAsync(ip, now, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException and not OperationCanceledException)
        {
            _events.Publish(new DomainEvent.PersistenceFailed("touch_instrument", null, null, e.Message));
        }
    }
}
