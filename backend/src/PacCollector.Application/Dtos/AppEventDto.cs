using PacCollector.Domain.Ports;

namespace PacCollector.Application.Dtos;

// un aviso en vivo, tal como viaja a la pantalla: { "type": "...", "data": { ... } }
public sealed record AppEventDto(string Type, object Data);

// EL CONTRATO de los avisos en vivo entre el backend y la pantalla.
//
// Los nombres de "type" y de cada campo de "data" se eligen aca, a proposito, y
// no dependen de como se llamen las clases internas. Renombrar una clase del
// dominio no cambia lo que recibe la pantalla.
//
// El mismo contrato esta escrito como ejemplos en
// frontend/src/domain/events/events.contract.json. Un test del backend y uno del
// frontend leen ese archivo: si un lado cambia un nombre, su test falla.
public static class AppEventContract
{
    public static AppEventDto ToWire(DomainEvent evt) => evt switch
    {
        DomainEvent.BeaconReceived e => new("beacon_received", new { ip = e.Ip, ts = e.Ts }),
        DomainEvent.InstrumentDiscovered e => new("instrument_discovered",
            new { serial = e.Serial, analyzerType = e.AnalyzerType, ip = e.Ip }),
        DomainEvent.SampleReceived e => new("sample_received",
            new { uuid = e.Uuid, serial = e.Serial, sampleIdentifier = e.SampleIdentifier, ibp = e.Ibp, fbp = e.Fbp }),
        DomainEvent.SampleDuplicateSkipped e => new("sample_duplicate_skipped",
            new { serial = e.Serial, sampleIdentifier = e.SampleIdentifier }),
        DomainEvent.SampleUpdated e => new("sample_updated",
            new { uuid = e.Uuid, serial = e.Serial, sampleIdentifier = e.SampleIdentifier }),
        DomainEvent.FolderDeliveryFinished e => new("folder_delivery_finished",
            new { serial = e.Serial, written = e.Written, failed = e.Failed, remaining = e.Remaining, error = e.Error }),
        DomainEvent.PluginParseFailed e => new("plugin_parse_failed",
            new { analyzerType = e.AnalyzerType, reason = e.Reason }),
        DomainEvent.UnknownPayloadReceived e => new("unknown_payload_received",
            new { analyzerType = e.AnalyzerType, sourceIp = e.SourceIp, bytes = e.Bytes, reason = e.Reason }),
        DomainEvent.PersistenceFailed e => new("persistence_failed",
            new { stage = e.Stage, serial = e.Serial, sampleIdentifier = e.SampleIdentifier, reason = e.Reason }),
        _ => new("server_error", new { message = $"aviso sin contrato: {evt.GetType().Name}" }),
    };
}
