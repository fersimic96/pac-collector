using PacCollector.Application.UseCases;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Services;

// Pide que se bajen a la carpeta destino las muestras que la esperan, y lo hace POR
// DETRAS: quien lo pide (la pantalla al guardar la carpeta, el arranque del programa)
// no se queda esperando a que termine.
//
// Un solo trabajo a la vez por equipo, para que dos pedidos seguidos no escriban la
// misma muestra dos veces. Si llega un pedido para un equipo que ya se esta bajando,
// se hace una pasada mas cuando termina: asi no se pierde lo que entro en el medio.
// Equipos distintos se bajan en paralelo y no se esperan entre si.
public sealed class FolderDeliveryQueue
{
    private readonly ISampleRepository _samples;
    private readonly Func<string, CancellationToken, Task> _deliver;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Job> _jobs = new(StringComparer.Ordinal);

    private sealed class Job
    {
        public bool Again;
        public Task Task = Task.CompletedTask;
    }

    public FolderDeliveryQueue(ISampleRepository samples, DeliverWaitingSamplesUseCase deliver)
        : this(samples, (serial, ct) => deliver.ExecuteAsync(serial, ct))
    {
    }

    // con la bajada como funcion: para probar la cola sola
    public FolderDeliveryQueue(ISampleRepository samples, Func<string, CancellationToken, Task> deliver)
    {
        _samples = samples;
        _deliver = deliver;
    }

    // pide la bajada de las muestras de un equipo. Vuelve enseguida.
    public void Request(string serial)
    {
        lock (_gate)
        {
            if (_jobs.TryGetValue(serial, out var running))
            {
                running.Again = true;
                return;
            }
            var job = new Job();
            _jobs[serial] = job;
            job.Task = Task.Run(() => RunAsync(serial, job));
        }
    }

    // pide la bajada para todos los equipos que tienen muestras esperando. Se usa al
    // arrancar y cuando cambia la configuracion completa. No lanza excepciones.
    public async Task RequestAllAsync(CancellationToken ct = default)
    {
        try
        {
            foreach (var serial in (await _samples.CountAwaitingFolderAsync(ct)).Keys)
                Request(serial);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // no se pudo leer la base: las muestras siguen esperando y bajan en el proximo pedido
        }
    }

    // espera a que no quede ningun trabajo en curso. Para los tests y para el cierre.
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running;
            lock (_gate) running = _jobs.Values.Select(j => j.Task).ToArray();
            if (running.Length == 0) return;
            await Task.WhenAll(running);
        }
    }

    private async Task RunAsync(string serial, Job job)
    {
        while (true)
        {
            try
            {
                await _deliver(serial, CancellationToken.None);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // la bajada avisa por su cuenta lo que falla; esto es para que un error
                // inesperado no deje el trabajo por detras con una excepcion sin atender
            }

            lock (_gate)
            {
                if (!job.Again)
                {
                    _jobs.Remove(serial);
                    return;
                }
                job.Again = false;
            }
        }
    }
}
