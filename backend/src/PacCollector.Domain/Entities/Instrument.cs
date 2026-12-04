using PacCollector.Domain.ValueObjects;

namespace PacCollector.Domain.Entities;

// las formas en que un equipo puede entregar sus resultados
public enum InstrumentConnection
{
    LimsEthernet,   // el equipo avisa por UDP y manda el resultado por TCP
    Print,          // el equipo imprime y el programa recibe la impresión
    Poll,           // hay que preguntarle al equipo (todavía sin conector)
}

public sealed class Instrument
{
    public AnalyzerSerial Serial { get; }
    public string AnalyzerType { get; set; }
    public string? Alias { get; private set; }
    public string? LastIp { get; set; }
    public string? Firmware { get; set; }
    public DateTimeOffset FirstSeenAt { get; }
    public DateTimeOffset LastSeenAt { get; set; }
    private ulong _totalSamples;
    public ulong TotalSamples
    {
        get => _totalSamples;
        set => _totalSamples = value;
    }
    public bool Enabled { get; set; }

    // cómo se comunica este equipo con el programa
    public InstrumentConnection Connection { get; set; } = InstrumentConnection.LimsEthernet;

    // texto libre del laboratorio (ubicación, responsable, etc.)
    public string? Notes { get; set; }

    // solo para la conexión por consulta (Poll):
    // puerto del equipo al que hay que llamar
    public int PollPort { get; set; } = 8825;
    // cada cuánto se le pregunta el estado, en milisegundos
    public int PollIntervalMs { get; set; } = 1000;
    // si se le pide el resultado cuando avisa que hay uno nuevo. Apagado de fábrica:
    // pedirlo hace que el equipo lo dé por entregado, y otro programa que lo espere no lo recibe.
    public bool PollReadResults { get; set; }
    // si se le confirma al equipo cada resultado guardado ("Set ResultAck"). Solo lo usan
    // los equipos que lo necesitan (el OptiFlash): sin la confirmacion siguen ofreciendo
    // el mismo resultado. Apagado de fabrica: es lo unico que el programa le manda a un
    // equipo que no es una pregunta, y un resultado confirmado ya no le llega a IRIS.
    public bool PollAckResults { get; set; }

    // increment atomico para el caso concurrente de muestras del mismo serial
    public ulong IncrementTotalSamples() => Interlocked.Increment(ref _totalSamples);

    public Instrument(
        AnalyzerSerial serial,
        string analyzerType,
        string? lastIp,
        string? firmware,
        DateTimeOffset firstSeenAt,
        DateTimeOffset lastSeenAt,
        string? alias,
        ulong totalSamples,
        bool enabled)
    {
        Serial = serial;
        AnalyzerType = analyzerType;
        LastIp = lastIp;
        Firmware = firmware;
        FirstSeenAt = firstSeenAt;
        LastSeenAt = lastSeenAt;
        Alias = alias;
        _totalSamples = totalSamples;
        Enabled = enabled;
    }

    public static Instrument NewDiscovered(
        AnalyzerSerial serial,
        string analyzerType,
        string? ip,
        DateTimeOffset now)
        => new(serial, analyzerType, ip, firmware: null, firstSeenAt: now, lastSeenAt: now,
               alias: null, totalSamples: 0, enabled: true);

    public void Touch(string? ip, DateTimeOffset now)
    {
        LastSeenAt = now;
        if (ip is not null)
            LastIp = ip;
    }

    public bool IsOnline(DateTimeOffset now, TimeSpan threshold)
        => (now - LastSeenAt) < threshold;


    public void SetAlias(string? alias)
    {
        if (alias is null)
        {
            Alias = null;
            return;
        }
        var trimmed = alias.Trim();
        Alias = trimmed.Length == 0 ? null : trimmed;
    }
}
