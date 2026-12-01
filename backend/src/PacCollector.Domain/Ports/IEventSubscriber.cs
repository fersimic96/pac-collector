using System.Threading.Channels;

namespace PacCollector.Domain.Ports;

// contrato para recibir los avisos que se publican por IEventBus.
// IEventBus es el lado que publica; este es el lado que escucha.
public interface IEventSubscriber
{
    // abre una suscripcion: los avisos llegan por reader hasta que se libera
    // (Dispose) lo que devuelve este metodo
    IDisposable Subscribe(out ChannelReader<DomainEvent> reader);
}
