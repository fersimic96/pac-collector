using PacCollector.Domain.Config;

namespace PacCollector.Domain.Ports;

// contrato de la configuracion de la aplicacion: leerla, reemplazarla y enterarse
// cuando cambia. La implementacion (donde y como se guarda) vive en Infrastructure.
public interface IConfigStore
{
    // devuelve una copia: quien la recibe puede modificarla sin afectar la guardada
    AppConfig Snapshot();

    // guarda la configuracion nueva completa y dispara Changed
    void Replace(AppConfig newConfig);

    // se dispara despues de cada Replace, con una copia de la configuracion nueva
    event EventHandler<AppConfig>? Changed;
}
