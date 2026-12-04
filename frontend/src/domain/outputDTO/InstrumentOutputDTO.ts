// cómo entrega sus resultados un equipo
export type InstrumentConnection = "lims_ethernet" | "print" | "poll";

// un equipo del catálogo, tal como lo entrega el backend
export interface InstrumentOutputDTO {
  serial: string;
  analyzerType: string;
  alias: string | null;
  lastIp: string | null;
  firmware: string | null;
  firstSeenAt: string;
  lastSeenAt: string;
  totalSamples: number;
  enabled: boolean;
  connection: InstrumentConnection;
  notes: string | null;
  // solo para la conexión por consulta
  pollPort: number;
  pollIntervalMs: number;
  pollReadResults: boolean;
  // si se le confirma al equipo cada resultado guardado (solo equipos que lo necesitan, como el OptiFlash)
  pollAckResults: boolean;
  // lo calcula el backend. Equipo que envía: dio señales de vida hace poco.
  // Equipo en consulta: está contestando ahora.
  online: boolean;
  // true si no hay dirección que mostrar: en Docker Desktop todos los equipos llegan
  // desde la misma dirección interna, que no es la de ninguno. lastIp viene vacía.
  addressUnavailable: boolean;
  // cuántas muestras de este equipo todavía tienen que bajar a su carpeta destino:
  // llegaron cuando no tenía una, o fallaron. Bajan solas al configurarla.
  waitingForFolder: number;
}

// datos de catálogo que se pueden cargar o cambiar. Lo que no se manda no se toca.
export interface SaveInstrumentInputDTO {
  analyzerType?: string;
  alias?: string;
  enabled?: boolean;
  connection?: InstrumentConnection;
  notes?: string;
  ip?: string;
  pollPort?: number;
  pollIntervalMs?: number;
  pollReadResults?: boolean;
  pollAckResults?: boolean;
}
