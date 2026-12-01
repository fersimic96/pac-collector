

import { useEffect, useState } from "react";
import {
  askFolder,
  config as configRepo,
  events,
  instruments as instrumentRepo,
  server,
} from "@/adapters/ui/services";
import type { PollDeviceStatusDTO, ServerStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { AppEvent } from "@/domain/events/AppEvent";
import { Instrument } from "@/domain/entities/Instrument";
import { onAccent } from "@/design-tokens/colors";
import { errorText } from "@/adapters/ui/useLoad";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { Dialog, ErrorNotice } from "@/presentation/components/common/Feedback";
import { InstrumentStateBadge } from "@/presentation/components/common/InstrumentStateBadge";
import { addressText, instrumentState } from "@/adapters/ui/instrumentState";
import { formatTime } from "@/adapters/ui/dates";

interface PendingInstrument {
  serial: string;
  analyzerType: string;
  ip: string | null;
}


// cada cuánto se vuelve a pedir el estado de los equipos
const REFRESH_MS = 5000;

export function Dashboard() {
  const [status, setStatus] = useState<ServerStatusDTO | null>(null);
  const [instruments, setInstruments] = useState<InstrumentOutputDTO[]>([]);
  const [feed, setFeed] = useState<FeedEntry[]>([]);
  const [pendingInstrument, setPendingInstrument] = useState<PendingInstrument | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  // los modelos salen de los plugins cargados, no de una lista escrita acá
  const typeNames = Object.keys(useInstrumentTypes()).sort();

  
  // el estado de los equipos se vuelve a pedir cada 5 segundos, igual que en la pantalla
  // Equipos. Antes solo se pedía al llegar una muestra: mientras tanto mostraba el estado viejo.
  useEffect(() => {
    refresh();
    const id = setInterval(refresh, REFRESH_MS);
    return () => clearInterval(id);
  }, []);

  
  useEffect(() => {
    const unsub = events.subscribe((e) => {
      handleEvent(e, setFeed, refresh, setPendingInstrument);
    });
    return unsub;
  }, []);

  const refresh = async () => {
    try {
      const [s, list] = await Promise.all([
        server.getStatus(),
        instrumentRepo.listAll(),
      ]);
      setStatus(s);
      setInstruments(list);
      setLoadError(null);
    } catch (e) {
      // antes solo se escribía en la consola: el panel quedaba vacío, igual que sin equipos
      setLoadError(errorText(e));
    }
  };

  const pollBySerial = new Map((status?.pollDevices ?? []).map((d) => [d.serial, d]));

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 24 }}>
      <header>
        <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Dashboard</h1>
        <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
          Estado en tiempo real de los equipos PAC
        </p>
      </header>

      {loadError && <ErrorNotice message={`No se pudo actualizar el panel: ${loadError}`} onRetry={refresh} />}

      <section style={{ display: "grid", gridTemplateColumns: "repeat(4, 1fr)", gap: 12 }}>
        <Stat label="Equipos detectados" value={instruments.length} />
        <Stat
          label="Equipos en línea"
          value={instruments.filter((i) => Instrument.isOnline(i)).length}
          accent="var(--green)"
        />
        <Stat label="Muestras hoy" value={status?.samplesToday ?? "—"} />
        <Stat
          label="Servidor"
          value={status ? `${status.serverIp}` : "…"}
          subtitle={status ? `UDP ${status.udpPort} · TCP ${status.tcpPort}` : ""}
          small
        />
      </section>

      <section
        style={{
          display: "grid",
          gridTemplateColumns: "1.4fr 1fr",
          gap: 16,
          alignItems: "start",
        }}
      >
        <Card title="Equipos">
          {instruments.length === 0 ? (
            <Empty
              text="Ningún equipo detectado todavía"
              hint={
                typeNames.length > 0
                  ? `Conectá un equipo al cable Ethernet. Hay plugin para: ${typeNames.join(", ")}.`
                  : "Conectá un equipo al cable Ethernet."
              }
            />
          ) : (
            <ul style={{ listStyle: "none", padding: 0, margin: 0, display: "flex", flexDirection: "column", gap: 8 }}>
              {instruments.map((inst) => (
                <InstrumentRow
                  key={inst.serial}
                  instrument={inst}
                  poll={pollBySerial.get(inst.serial)}
                  pollRunning={status?.pollRunning === true}
                />
              ))}
            </ul>
          )}
        </Card>

        <Card title="Actividad en vivo">
          {feed.length === 0 ? (
            <Empty text="Esperando eventos…" hint="Beacons UDP, conexiones TCP, muestras nuevas." />
          ) : (
            <ul style={{ listStyle: "none", padding: 0, margin: 0, maxHeight: 360, overflow: "auto", display: "flex", flexDirection: "column", gap: 6 }}>
              {feed.slice(0, 50).map((entry, i) => (
                <li
                  key={i}
                  style={{
                    fontSize: 11,
                    color: "var(--fg-muted)",
                    fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
                    display: "flex",
                    gap: 8,
                  }}
                >
                  <span style={{ color: entry.color, minWidth: 8 }}>●</span>
                  <span style={{ color: "var(--fg-dim)", minWidth: 60 }}>{entry.time}</span>
                  <span style={{ color: "var(--fg)" }}>{entry.title}</span>
                  {entry.subtitle && <span>{entry.subtitle}</span>}
                </li>
              ))}
            </ul>
          )}
        </Card>
      </section>

      {pendingInstrument && (
        <NewInstrumentModal
          instrument={pendingInstrument}
          onClose={() => setPendingInstrument(null)}
        />
      )}
    </div>
  );
}

interface FeedEntry {
  time: string;
  color: string;
  title: string;
  subtitle?: string;
}

function handleEvent(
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
    case "sample_held":
      entry = {
        time,
        color: "var(--amber)",
        title: `muestra ${e.data.sampleIdentifier} retenida`,
        subtitle: e.data.reason,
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

function Stat({
  label,
  value,
  subtitle,
  accent,
  small,
}: {
  label: string;
  value: string | number;
  subtitle?: string;
  accent?: string;
  small?: boolean;
}) {
  return (
    <div
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <div style={{ fontSize: 11, color: "var(--fg-muted)", marginBottom: 6 }}>{label}</div>
      <div
        style={{
          fontSize: small ? 16 : 24,
          fontWeight: 600,
          color: accent ?? "var(--fg)",
          fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
          letterSpacing: -0.5,
        }}
      >
        {value}
      </div>
      {subtitle && (
        <div style={{ fontSize: 11, color: "var(--fg-muted)", marginTop: 4 }}>{subtitle}</div>
      )}
    </div>
  );
}

function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <h2 style={{ margin: "0 0 12px", fontSize: 13, fontWeight: 500, color: "var(--fg)" }}>
        {title}
      </h2>
      {children}
    </div>
  );
}

function Empty({ text, hint }: { text: string; hint?: string }) {
  return (
    <div
      style={{
        padding: "24px 8px",
        textAlign: "center",
        color: "var(--fg-muted)",
        fontSize: 12,
      }}
    >
      <div>{text}</div>
      {hint && <div style={{ marginTop: 6, color: "var(--fg-dim)", fontSize: 11 }}>{hint}</div>}
    </div>
  );
}

function NewInstrumentModal({
  instrument,
  onClose,
}: {
  instrument: PendingInstrument;
  onClose: () => void;
}) {
  const [outputDir, setOutputDir] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const pick = async () => {
    const folder = askFolder("Carpeta de salida para " + instrument.analyzerType);
    if (folder) setOutputDir(folder);
  };

  const save = async () => {
    if (!outputDir) return;
    setSaving(true);
    setError(null);
    try {
      const cfg = await configRepo.load();
      const existing = cfg.instruments[instrument.analyzerType] ?? {
        enabled: true,
        alias: null,
        outputDir: null,
        recentDir: null,
        showKey: null,
        showUnit: null,
        selectedParameters: null,
        hotFolderDir: null,
        hotFolderFormat: null,
      };
      await configRepo.save({
        ...cfg,
        instruments: {
          ...cfg.instruments,
          [instrument.analyzerType]: { ...existing, outputDir },
        },
      });
      onClose();
    } catch (e) {
      // la ventana queda abierta, con la carpeta elegida, para poder reintentar
      setError(`No se pudo guardar la carpeta: ${errorText(e)}`);
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog title="Equipo nuevo detectado" onClose={onClose}>
      <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
        <div>
          <p style={{ margin: 0, fontSize: 12, color: "var(--fg-muted)" }}>
            {instrument.analyzerType} · SN {instrument.serial}
            {instrument.ip ? ` · ${instrument.ip}` : ""}
          </p>
        </div>

        <p style={{ margin: 0, fontSize: 12, color: "var(--fg)" }}>
          Elegí la carpeta donde se van a guardar las muestras de este equipo.
          Si omitís, se usa la carpeta global de la configuración.
        </p>

        <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
          <div
            style={{
              flex: 1,
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              padding: "6px 10px",
              fontSize: 12,
              color: outputDir ? "var(--fg)" : "var(--fg-dim)",
              fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
          >
            {outputDir ?? "— ninguna carpeta elegida —"}
          </div>
          <button
            type="button"
            onClick={pick}
            style={{
              padding: "6px 14px",
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              color: "var(--fg)",
              fontSize: 12,
              cursor: "pointer",
            }}
          >
            Elegir…
          </button>
        </div>

        {error && <ErrorNotice message={error} />}

        <div style={{ display: "flex", justifyContent: "flex-end", gap: 8, marginTop: 4 }}>
          <button
            type="button"
            onClick={onClose}
            style={{
              padding: "7px 18px",
              background: "transparent",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              color: "var(--fg-muted)",
              fontSize: 12,
              cursor: "pointer",
            }}
          >
            Omitir por ahora
          </button>
          <button
            type="button"
            onClick={save}
            disabled={!outputDir || saving}
            style={{
              padding: "7px 18px",
              background: outputDir ? "var(--accent)" : "var(--bg-elev-3)",
              border: "1px solid " + (outputDir ? "var(--accent)" : "var(--border)"),
              borderRadius: "var(--radius-sm)",
              color: outputDir ? onAccent : "var(--fg-dim)",
              fontSize: 12,
              fontWeight: 500,
              cursor: outputDir ? "pointer" : "not-allowed",
            }}
          >
            {saving ? "Guardando…" : "Guardar carpeta"}
          </button>
        </div>
      </div>
    </Dialog>
  );
}

// una fila del panel: el mismo estado que muestra la pantalla Equipos
function InstrumentRow({
  instrument,
  poll,
  pollRunning,
}: {
  instrument: InstrumentOutputDTO;
  poll: PollDeviceStatusDTO | undefined;
  pollRunning: boolean;
}) {
  const state = instrumentState(instrument, poll, pollRunning);
  const address = addressText(instrument);
  return (
    <li
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        padding: 10,
        background: "var(--bg-elev-3)",
        borderRadius: "var(--radius-sm)",
        border: "1px solid var(--border)",
      }}
    >
      <div>
        <div style={{ fontWeight: 500, fontSize: 13 }}>{Instrument.displayName(instrument)}</div>
        <div style={{ fontSize: 11, color: "var(--fg-muted)" }} title={address.hint ?? undefined}>
          {instrument.lastIp ? address.text : `dirección ${address.text === "—" ? "sin cargar" : address.text}`} ·{" "}
          {instrument.totalSamples} muestra{instrument.totalSamples === 1 ? "" : "s"}
        </div>
      </div>
      <div style={{ fontSize: 11 }}>
        <InstrumentStateBadge state={state} />
      </div>
    </li>
  );
}
