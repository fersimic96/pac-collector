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
  // lo calcula el backend: el equipo dio señales de vida hace poco
  online: boolean;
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
}
