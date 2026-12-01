using PacCollector.Application.Dtos;
using PacCollector.Domain.Ports;

namespace PacCollector.Application.UseCases;

// las dos formas de recibir datos de los equipos
public enum ReceptionKind
{
    Lims,   // por red: aviso UDP + mensaje TCP
    Print,  // por impresion
    Poll,   // por consulta: el programa llama al equipo
}

// arranca una recepcion. Si ya estaba corriendo no hace nada.
public sealed class StartReceptionUseCase
{
    private readonly IListenerControl _listeners;

    public StartReceptionUseCase(IListenerControl listeners) => _listeners = listeners;

    // devuelve null si quedo corriendo, o el motivo por el que no pudo arrancar
    public string? Execute(ReceptionKind kind)
    {
        if (kind == ReceptionKind.Lims)
        {
            _listeners.StartLims();
            return _listeners.LimsRunning ? null : _listeners.LimsError ?? "no se pudo arrancar la recepción por red";
        }
        if (kind == ReceptionKind.Poll)
        {
            _listeners.StartPoll();
            return _listeners.PollRunning ? null : _listeners.PollError ?? "no se pudo arrancar la consulta a los equipos";
        }
        _listeners.StartPrint();
        return _listeners.PrintRunning ? null : _listeners.PrintError ?? "no se pudo arrancar la recepción por impresión";
    }
}

// detiene una recepcion. Si ya estaba detenida no hace nada.
public sealed class StopReceptionUseCase
{
    private readonly IListenerControl _listeners;

    public StopReceptionUseCase(IListenerControl listeners) => _listeners = listeners;

    public void Execute(ReceptionKind kind)
    {
        if (kind == ReceptionKind.Lims) _listeners.StopLims();
        else if (kind == ReceptionKind.Poll) _listeners.StopPoll();
        else _listeners.StopPrint();
    }
}

// al iniciar el programa: arranca lo que la configuracion dice que arranque solo
public sealed class AutoStartReceptionUseCase
{
    private readonly IConfigStore _config;
    private readonly IListenerControl _listeners;

    public AutoStartReceptionUseCase(IConfigStore config, IListenerControl listeners)
    {
        _config = config;
        _listeners = listeners;
    }

    public void Execute()
    {
        var general = _config.Snapshot().General;
        if (!general.AutoStartServer) return;
        _listeners.StartLims();
        if (general.PrintServerEnabled) _listeners.StartPrint();
        if (general.PollEnabled) _listeners.StartPoll();
    }
}

// arma el estado que muestra la barra superior de la pantalla
public sealed class GetServerStatusUseCase
{
    private readonly IConfigStore _config;
    private readonly IListenerControl _listeners;
    private readonly IInstrumentRepository _instruments;
    private readonly ISampleRepository _samples;
    private readonly TimeProvider _time;

    public GetServerStatusUseCase(
        IConfigStore config,
        IListenerControl listeners,
        IInstrumentRepository instruments,
        ISampleRepository samples,
        TimeProvider time)
    {
        _config = config;
        _listeners = listeners;
        _instruments = instruments;
        _samples = samples;
        _time = time;
    }

    public async Task<ServerStatusDto> ExecuteAsync(CancellationToken ct = default)
    {
        var general = _config.Snapshot().General;
        var instruments = await _instruments.ListAllAsync(ct);

        // "hoy" empieza a la medianoche de la hora local de la maquina, no a la de UTC
        var now = _time.GetLocalNow();
        var startOfToday = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        var samplesToday = await _samples.CountReceivedSinceAsync(startOfToday, ct);

        return new ServerStatusDto(
            ServerIp: general.SelectedIp ?? "auto",
            TcpPort: _listeners.LimsRunning ? _listeners.LimsTcpPort : general.LimsTcpPort,
            UdpPort: _listeners.LimsRunning ? _listeners.LimsUdpPort : general.LimsUdpPort,
            InstrumentsCount: instruments.Count,
            SamplesToday: samplesToday,
            Running: _listeners.LimsRunning,
            PrintRunning: _listeners.PrintRunning,
            // si esta corriendo, el puerto realmente abierto; si no, el que se va a usar al arrancar
            PrintPort: _listeners.PrintRunning ? _listeners.PrintPort : general.PrintPort,
            ListenerError: _listeners.LimsError,
            PrintListenerError: _listeners.PrintError,
            ListenerWarning: _listeners.LimsWarning,
            PollRunning: _listeners.PollRunning,
            PollError: _listeners.PollError,
            PollDevices: _listeners.PollDevices);
    }
}
