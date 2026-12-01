using PacCollector.Domain.Entities;

namespace PacCollector.Application.Dtos;

// un equipo del catalogo, tal como lo ve la pantalla
public sealed record InstrumentOutputDto(
    string Serial,
    string AnalyzerType,
    string? Alias,
    string? LastIp,
    string? Firmware,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset LastSeenAt,
    ulong TotalSamples,
    bool Enabled,
    // "lims_ethernet", "print" o "poll"
    string Connection,
    string? Notes,
    // solo para la conexion por consulta
    int PollPort,
    int PollIntervalMs,
    bool PollReadResults,
    // lo calcula el backend: el equipo dio señales de vida hace menos del plazo configurado
    bool Online)
{
    // onlineThreshold: el equipo figura en linea si se lo vio hace menos de ese tiempo
    // (sale de la configuracion: general.onlineThresholdSeconds)
    public static InstrumentOutputDto FromEntity(Instrument i, DateTimeOffset now, TimeSpan onlineThreshold) => new(
        Serial: i.Serial.AsString,
        AnalyzerType: i.AnalyzerType,
        Alias: i.Alias,
        LastIp: i.LastIp,
        Firmware: i.Firmware,
        FirstSeenAt: i.FirstSeenAt,
        LastSeenAt: i.LastSeenAt,
        TotalSamples: i.TotalSamples,
        Enabled: i.Enabled,
        Connection: ConnectionText(i.Connection),
        Notes: i.Notes,
        PollPort: i.PollPort,
        PollIntervalMs: i.PollIntervalMs,
        PollReadResults: i.PollReadResults,
        Online: i.IsOnline(now, onlineThreshold));

    public static string ConnectionText(InstrumentConnection c) => c switch
    {
        InstrumentConnection.Print => "print",
        InstrumentConnection.Poll => "poll",
        _ => "lims_ethernet",
    };

    public static InstrumentConnection? ParseConnection(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "lims_ethernet" or "lims" or "limsethernet" => InstrumentConnection.LimsEthernet,
        "print" => InstrumentConnection.Print,
        "poll" => InstrumentConnection.Poll,
        _ => null,
    };
}
