using PacCollector.Domain.Config;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.Tests.UseCases;

// configuracion en memoria, con el mismo comportamiento de copias que la real
internal sealed class FakeConfigStore : IConfigStore
{
    private AppConfig _config;

    public FakeConfigStore(AppConfig? initial = null) => _config = (initial ?? new AppConfig()).Clone();

    public int ReplaceCount { get; private set; }

    public event EventHandler<AppConfig>? Changed;

    public AppConfig Snapshot() => _config.Clone();

    public AppConfig Update(Action<AppConfig> change)
    {
        var current = Snapshot();
        change(current);
        Replace(current);
        return Snapshot();
    }

    public void Replace(AppConfig newConfig)
    {
        _config = newConfig.Clone();
        ReplaceCount++;
        Changed?.Invoke(this, _config.Clone());
    }
}
