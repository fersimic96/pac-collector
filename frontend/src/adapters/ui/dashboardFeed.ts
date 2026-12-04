// Panel: convierte cada aviso en vivo del backend en un renglón de la lista "Actividad en vivo".
import { config as configRepo } from "@/adapters/ui/services";
import type { AppEvent } from "@/domain/events/AppEvent";
import { formatTime } from "@/adapters/ui/dates";

export interface PendingInstrument {
  serial: string;
  analyzerType: string;
  ip: string | null;
}

export interface FeedEntry {
  time: string;
  color: string;
  title: string;
  subtitle?: string;
}

export function handleEvent(
  e: AppEvent,
  setFeed: React.Dispatch<React.SetStateAction<FeedEntry[]>>,
  refresh: () => void,
  setPending: React.Dispatch<React.SetStateAction<PendingInstrument | null>>,
) {
  const time = formatTime();
  let entry: FeedEntry | null = null;

  switch (e.type) {
    case "beacon_received":
      entry = { time, color: "var(--fg-dim)", title: "beacon", subtitle: e.data.ip };
      break;
    case "instrument_discovered":
      entry = {
        time,
        color: "var(--accent)",
        title: `equipo nuevo: ${e.data.serial} (${e.data.analyzerType})`,
        subtitle: e.data.ip ?? "",
      };
      
      configRepo.load().then((cfg) => {
        const inst = cfg.instruments[e.data.analyzerType];
        if (!inst?.outputDir) {
          setPending({ serial: e.data.serial, analyzerType: e.data.analyzerType, ip: e.data.ip });
        }
      });
      refresh();
      break;
    case "sample_received":
      entry = {
        time,
        color: "var(--green)",
        title: `muestra ${e.data.sampleIdentifier}`,
        subtitle: `SN ${e.data.serial}` + (e.data.ibp ? ` · IBP ${e.data.ibp.toFixed(1)}` : ""),
      };
      refresh();
      break;
    case "sample_duplicate_skipped":
      entry = {
        time,
        color: "var(--amber)",
        title: `duplicado omitido`,
        subtitle: `${e.data.serial} ${e.data.sampleIdentifier}`,
      };
      break;
    case "sample_updated":
      entry = {
        time,
        color: "var(--amber)",
        title: `muestra ${e.data.sampleIdentifier} actualizada`,
        subtitle: `SN ${e.data.serial} · el equipo la reenvió con datos distintos`,
      };
      refresh();
      break;
    case "folder_delivery_finished":
      entry = {
        time,
        color: e.data.failed > 0 ? "var(--amber)" : "var(--green)",
        title:
          e.data.written === 1
            ? "1 muestra bajó a su carpeta"
            : `${e.data.written} muestras bajaron a su carpeta`,
        subtitle:
          `SN ${e.data.serial}` +
          (e.data.failed > 0 ? ` · se cortó: ${e.data.error ?? "sin detalle"} · esperan ${e.data.remaining}` : ""),
      };
      break;
    case "plugin_parse_failed":
      entry = {
        time,
        color: "var(--red)",
        title: `parse fail: ${e.data.analyzerType}`,
        subtitle: e.data.reason,
      };
      break;
    case "unknown_payload_received":
      entry = {
        time,
        color: "var(--amber)",
        title: `payload desconocido (${e.data.analyzerType ?? "sin tipo"})`,
        subtitle: `${e.data.bytes}B de ${e.data.sourceIp ?? "?"} → guardado en _unknown/`,
      };
      break;
  }

  if (entry) setFeed((prev) => [entry!, ...prev].slice(0, 200));
}
