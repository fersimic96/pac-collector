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

    // cambia UNA PARTE de la configuracion sin pisar lo que otro este cambiando al
    // mismo tiempo: lee la actual, le aplica el cambio y la guarda, todo como una
    // sola operacion. Devuelve la configuracion resultante.
    AppConfig Update(Action<AppConfig> change);

    // se dispara despues de cada Replace, con una copia de la configuracion nueva
    event EventHandler<AppConfig>? Changed;
}
