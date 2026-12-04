using PacCollector.Infrastructure.Filesystem;
using Serilog;

namespace PacCollector.Api;

// corre la limpieza de carpetas al arrancar y despues cada seis horas
public sealed class StorageMaintenanceService : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly StorageMaintenance _maintenance;

    public StorageMaintenanceService(StorageMaintenance maintenance) => _maintenance = maintenance;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        do
        {
            try { _maintenance.Run(); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // la limpieza nunca tiene que tirar abajo el programa
                Log.Warning(e, "La limpieza de carpetas falló; se reintenta en la próxima pasada");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
