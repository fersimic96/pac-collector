// Los avisos en vivo que manda el backend, tal como viajan.
//
// Este archivo es el lado del frontend del contrato. El lado del backend es
// AppEventContract (backend/src/PacCollector.Application/Dtos/AppEventDto.cs).
// Los dos se comprueban contra los mismos ejemplos: events.contract.json.

export type AppEvent =
  | { type: "beacon_received"; data: { ip: string; ts: string } }
  | { type: "instrument_discovered"; data: { serial: string; analyzerType: string; ip: string | null } }
  | {
      type: "sample_received";
      data: {
        uuid: string;
        serial: string;
        sampleIdentifier: string;
        ibp: number | null;
        fbp: number | null;
      };
    }
  | { type: "sample_duplicate_skipped"; data: { serial: string; sampleIdentifier: string } }
  | { type: "sample_updated"; data: { uuid: string; serial: string; sampleIdentifier: string } }
  | {
      // terminó de bajar a la carpeta destino de un equipo las muestras que la esperaban
      type: "folder_delivery_finished";
      data: { serial: string; written: number; failed: number; remaining: number; error: string | null };
    }
  | { type: "plugin_parse_failed"; data: { analyzerType: string; reason: string } }
  | {
      type: "unknown_payload_received";
      data: {
        analyzerType: string | null;
        sourceIp: string | null;
        bytes: number;
        reason: string;
      };
    }
  | {
      type: "persistence_failed";
      data: {
        stage: string;
        serial: string | null;
        sampleIdentifier: string | null;
        reason: string;
      };
    };

export type AppEventType = AppEvent["type"];

// los campos que tiene que traer "data" en cada tipo de aviso
const REQUIRED_FIELDS: Record<AppEventType, readonly string[]> = {
  beacon_received: ["ip", "ts"],
  instrument_discovered: ["serial", "analyzerType", "ip"],
  sample_received: ["uuid", "serial", "sampleIdentifier", "ibp", "fbp"],
  sample_duplicate_skipped: ["serial", "sampleIdentifier"],
  sample_updated: ["uuid", "serial", "sampleIdentifier"],
  folder_delivery_finished: ["serial", "written", "failed", "remaining", "error"],
  plugin_parse_failed: ["analyzerType", "reason"],
  unknown_payload_received: ["analyzerType", "sourceIp", "bytes", "reason"],
  persistence_failed: ["stage", "serial", "sampleIdentifier", "reason"],
};

export const APP_EVENT_TYPES = Object.keys(REQUIRED_FIELDS) as AppEventType[];

// convierte lo que llegó por la conexión en un aviso conocido, o null si no lo es.
// Un aviso de un tipo desconocido o al que le falta un campo se descarta acá, en
// un solo lugar, en vez de romper cada pantalla que lo use.
export function parseAppEvent(raw: unknown): AppEvent | null {
  if (typeof raw !== "object" || raw === null) return null;
  const { type, data } = raw as { type?: unknown; data?: unknown };
  if (typeof type !== "string" || !(type in REQUIRED_FIELDS)) return null;
  if (typeof data !== "object" || data === null) return null;
  for (const field of REQUIRED_FIELDS[type as AppEventType]) {
    if (!(field in data)) return null;
  }
  return raw as AppEvent;
}
