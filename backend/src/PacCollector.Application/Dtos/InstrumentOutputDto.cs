using PacCollector.Domain.Entities;
using PacCollector.Domain.Ports;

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
    // si se le confirma al equipo cada resultado guardado (solo equipos que lo necesitan)
    bool PollAckResults,
    // lo calcula el backend. Equipo que envia: dio señales de vida hace menos del plazo
    // configurado. Equipo en consulta: esta contestando ahora.
    bool Online,
    // true si la direccion guardada no es la del equipo sino la interna compartida de
    // Docker Desktop. En ese caso LastIp viaja vacia: no hay direccion que mostrar.
    bool AddressUnavailable = false,
    // cuantas muestras de este equipo todavia tienen que bajar a su carpeta destino:
    // llegaron cuando no tenia una, o fallaron. Bajan solas al configurarla.
    int WaitingForFolder = 0)
{
    // onlineThreshold: el equipo figura en linea si se lo vio hace menos de ese tiempo
    // (sale de la configuracion: general.onlineThresholdSeconds)
    //
    // poll: lo que se sabe del equipo si se lo esta consultando. Mientras contesta
    // esta en linea, mande o no un resultado; antes figuraba fuera de linea porque
    // solo se miraba cuando habia mandado algo por ultima vez.
    public static InstrumentOutputDto FromEntity(
        Instrument i, DateTimeOffset now, TimeSpan onlineThreshold, PollDeviceStatus? poll = null, bool addressShared = false)
    {
        var polled = i.Connection == InstrumentConnection.Poll && poll is not null;
        var lastSeen = poll?.LastSeenAt is { } seen && seen > i.LastSeenAt ? seen : i.LastSeenAt;
        return FromEntity(i, lastSeen, polled ? poll!.Connected : i.IsOnline(now, onlineThreshold), addressShared);
    }

    private static InstrumentOutputDto FromEntity(Instrument i, DateTimeOffset lastSeen, bool online, bool addressShared) => new(
        Serial: i.Serial.AsString,
        AnalyzerType: i.AnalyzerType,
        Alias: i.Alias,
        LastIp: addressShared ? null : i.LastIp,
        Firmware: i.Firmware,
        FirstSeenAt: i.FirstSeenAt,
        LastSeenAt: lastSeen,
        TotalSamples: i.TotalSamples,
        Enabled: i.Enabled,
        Connection: ConnectionText(i.Connection),
        Notes: i.Notes,
        PollPort: i.PollPort,
        PollIntervalMs: i.PollIntervalMs,
        PollReadResults: i.PollReadResults,
        PollAckResults: i.PollAckResults,
        Online: online,
        AddressUnavailable: addressShared);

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
