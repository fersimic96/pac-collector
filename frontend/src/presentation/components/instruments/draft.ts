// Pantalla de Equipos: el borrador del formulario de alta y edición,
// y cómo se pasa de un equipo al borrador y del borrador a lo que se le manda al backend.
import type {
  InstrumentConnection,
  InstrumentOutputDTO,
  SaveInstrumentInputDTO,
} from "@/domain/outputDTO/InstrumentOutputDTO";

export const CONNECTION_LABEL: Record<InstrumentConnection, string> = {
  lims_ethernet: "Red (el equipo envía)",
  print: "Impresión",
  poll: "Consulta (el programa pregunta)",
};

// lo que se está escribiendo en el formulario
export interface Draft {
  // null = equipo nuevo
  editingSerial: string | null;
  serial: string;
  analyzerType: string;
  alias: string;
  connection: InstrumentConnection;
  ip: string;
  enabled: boolean;
  notes: string;
  pollPort: string;
  pollIntervalMs: string;
  pollReadResults: boolean;
  pollAckResults: boolean;
}

export const EMPTY_DRAFT: Draft = {
  editingSerial: null,
  serial: "",
  analyzerType: "",
  alias: "",
  connection: "lims_ethernet",
  ip: "",
  enabled: true,
  notes: "",
  pollPort: "8825",
  pollIntervalMs: "1000",
  pollReadResults: false,
  pollAckResults: false,
};

export function draftOf(i: InstrumentOutputDTO): Draft {
  return {
    editingSerial: i.serial,
    serial: i.serial,
    analyzerType: i.analyzerType,
    alias: i.alias ?? "",
    connection: i.connection,
    ip: i.lastIp ?? "",
    enabled: i.enabled,
    notes: i.notes ?? "",
    pollPort: String(i.pollPort),
    pollIntervalMs: String(i.pollIntervalMs),
    pollReadResults: i.pollReadResults,
    pollAckResults: i.pollAckResults,
  };
}

export function inputOf(d: Draft): SaveInstrumentInputDTO {
  const input: SaveInstrumentInputDTO = {
    analyzerType: d.analyzerType.trim(),
    alias: d.alias,
    connection: d.connection,
    ip: d.ip,
    enabled: d.enabled,
    notes: d.notes,
  };
  if (d.connection === "poll") {
    input.pollPort = Number.parseInt(d.pollPort, 10);
    input.pollIntervalMs = Number.parseInt(d.pollIntervalMs, 10);
    input.pollReadResults = d.pollReadResults;
    // sin leer resultados no hay nada que confirmar
    input.pollAckResults = d.pollReadResults && d.pollAckResults;
  }
  return input;
}
