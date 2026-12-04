using PacCollector.Domain.Ports;

namespace PacCollector.Infrastructure.Platform;

// las ultimas lineas del registro de actividad, en memoria. Al llegar al tope
// se descarta la mas vieja. Se pierde al cerrar el programa: lo duradero es el
// archivo de logs.
public sealed class InMemoryActivityLog : IActivityLog
{
    private readonly Lock _gate = new();
    private readonly LinkedList<ActivityEntry> _entries = new();
    private readonly int _capacity;
    private long _lastId;

    public InMemoryActivityLog(int capacity = 1000) => _capacity = Math.Max(1, capacity);

    public void Add(string level, string text, string? detail = null, DateTimeOffset? at = null)
    {
        lock (_gate)
        {
            _entries.AddLast(new ActivityEntry(++_lastId, at ?? DateTimeOffset.UtcNow, level, text, detail));
            while (_entries.Count > _capacity) _entries.RemoveFirst();
        }
    }

    public IReadOnlyList<ActivityEntry> ListAfter(long afterId, int limit)
    {
        limit = Math.Clamp(limit, 1, _capacity);
        lock (_gate)
        {
            // quien pide tiene un numero que este registro todavia no dio: el programa se
            // reinicio y la numeracion empezo de nuevo. Se le manda todo.
            if (afterId > _lastId) afterId = 0;
            var newer = _entries.Where(e => e.Id > afterId).ToList();
            return newer.Count <= limit ? newer : newer.GetRange(newer.Count - limit, limit);
        }
    }
}
