using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;
using PacCollector.Domain.ValueObjects;

namespace PacCollector.Application.Services;

// PASO 4 del camino de la muestra: anotar en el catalogo que el equipo dio
// señales de vida. Si es la primera vez que se lo ve, lo da de alta.
public sealed class InstrumentCatalogStep
{
    private readonly IInstrumentRepository _instruments;
    private readonly IEventBus _events;
    private readonly IHostInfo? _host;

    public InstrumentCatalogStep(IInstrumentRepository instruments, IEventBus events, IHostInfo? host)
    {
        _instruments = instruments;
        _events = events;
        _host = host;
    }

    // devuelve si el equipo esta habilitado. De un equipo deshabilitado se guarda
    // el mensaje, pero no se crea la muestra.
    public async Task<bool> RegisterContactAsync(
        Sample sample, string analyzerType, RawMessageChannel channel, string? sourceIp, DateTimeOffset now, CancellationToken ct)
    {
        var serial = sample.Serial.AsString;
        // en Docker Desktop todo llega desde la misma direccion interna: no es la del
        // equipo y no se anota como suya (la del mensaje original se conserva igual)
        var address = _host?.IsSharedSourceAddress(sourceIp) == true ? null : sourceIp;
        var existing = await _instruments.FindBySerialAsync(serial, ct);
        if (existing is not null)
        {
            existing.Touch(address, now);
            await _instruments.UpsertOnContactAsync(existing, ct);
            return existing.Enabled;
        }

        var discovered = Instrument.NewDiscovered(AnalyzerSerial.Create(serial), analyzerType, address, now);
        discovered.Connection = channel switch
        {
            RawMessageChannel.Print => InstrumentConnection.Print,
            RawMessageChannel.Poll => InstrumentConnection.Poll,
            _ => InstrumentConnection.LimsEthernet,
        };
        await _instruments.UpsertOnContactAsync(discovered, ct);
        _events.Publish(new DomainEvent.InstrumentDiscovered(serial, analyzerType, address));
        return true;
    }

    public Task CountSampleAsync(string serial) => _instruments.IncrementSampleCountAsync(serial);
}
