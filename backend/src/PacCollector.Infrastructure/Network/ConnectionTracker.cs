namespace PacCollector.Infrastructure.Network;

// Lleva la cuenta de las conexiones que se estan atendiendo, para poder apagar
// de forma ordenada: al detener un servidor se deja de aceptar conexiones nuevas
// y se ESPERA a que terminen las que estaban en curso.
//
// Antes la misma señal que detenia el servidor cortaba tambien las conexiones en
// curso: si una estaba guardando una muestra, la escritura quedaba a la mitad.
internal sealed class ConnectionTracker
{
    private readonly Lock _gate = new();
    private readonly HashSet<Task> _active = new();

    // token que reciben las conexiones: se cancela solo si se vence el plazo de espera
    private readonly CancellationTokenSource _hardStop = new();

    public CancellationToken ConnectionToken => _hardStop.Token;

    public int ActiveCount { get { lock (_gate) return _active.Count; } }

    // empieza a atender una conexion y la anota hasta que termine
    public void Run(Func<CancellationToken, Task> handle)
    {
        var task = handle(_hardStop.Token);
        lock (_gate) _active.Add(task);
        _ = task.ContinueWith(t =>
        {
            lock (_gate) _active.Remove(t);
        }, TaskScheduler.Default);
    }

    // espera a que terminen las conexiones en curso. Si pasa el plazo, las corta.
    // Devuelve cuantas hubo que cortar.
    public async Task<int> DrainAsync(TimeSpan grace)
    {
        Task[] pending;
        lock (_gate) pending = _active.ToArray();
        if (pending.Length == 0) return 0;

        var all = Task.WhenAll(pending);
        if (await Task.WhenAny(all, Task.Delay(grace)).ConfigureAwait(false) == all) return 0;

        var cut = ActiveCount;
        _hardStop.Cancel();
        try { await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false); }
        catch { /* se estan cortando */ }
        return cut;
    }
}
