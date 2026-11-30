import { useEffect, useState } from "react";
import { instruments as repo, server } from "@/adapters/ui/services";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import type {
  InstrumentConnection,
  InstrumentOutputDTO,
  SaveInstrumentInputDTO,
} from "@/domain/outputDTO/InstrumentOutputDTO";
import type { PollDeviceStatusDTO, ServerStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import { onAccent } from "@/design-tokens/colors";
import { errorText } from "@/adapters/ui/useLoad";
import { useSortedRows } from "@/adapters/ui/sorting";
import { ErrorNotice, SortHeader } from "@/presentation/components/common/Feedback";
import { InstrumentStateBadge } from "@/presentation/components/common/InstrumentStateBadge";
import { addressText, instrumentState } from "@/adapters/ui/instrumentState";
import { formatDateTime } from "@/adapters/ui/dates";

// El catálogo de equipos: los que el programa descubrió porque mandaron algo y
// los que se cargan a mano. Acá se dan de alta, se editan y se habilitan.

const CONNECTION_LABEL: Record<InstrumentConnection, string> = {
  lims_ethernet: "Red (el equipo envía)",
  print: "Impresión",
  poll: "Consulta (el programa pregunta)",
};

// columnas de la tabla que se pueden ordenar
const COLUMNS: Array<{ key: string; label: string }> = [
  { key: "state", label: "Estado" },
  { key: "serial", label: "Serie" },
  { key: "type", label: "Tipo" },
  { key: "alias", label: "Alias" },
  { key: "connection", label: "Conexión" },
  { key: "ip", label: "Dirección" },
  { key: "samples", label: "Muestras" },
  { key: "seen", label: "Última actividad" },
];

// lo que se está escribiendo en el formulario
interface Draft {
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
}

const EMPTY_DRAFT: Draft = {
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
};

function draftOf(i: InstrumentOutputDTO): Draft {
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
  };
}

function inputOf(d: Draft): SaveInstrumentInputDTO {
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
  }
  return input;
}

export function InstrumentsView() {
  const types = useInstrumentTypes();
  const [list, setList] = useState<InstrumentOutputDTO[]>([]);
  const [status, setStatus] = useState<ServerStatusDTO | null>(null);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [saving, setSaving] = useState(false);
  // error de una acción (guardar, iniciar la consulta)
  const [error, setError] = useState<string | null>(null);
  // error al traer la lista. Va aparte: se borra solo cuando la lista vuelve a cargar.
  const [loadError, setLoadError] = useState<string | null>(null);

  const refresh = async () => {
    try {
      const [items, st] = await Promise.all([repo.listAll(), server.getStatus()]);
      setList(items);
      setStatus(st);
      setLoadError(null);
    } catch (e) {
      setLoadError(errorText(e));
    }
  };

  useEffect(() => {
    refresh();
    const id = setInterval(refresh, 5000);
    return () => clearInterval(id);
  }, []);

  const save = async () => {
    if (!draft) return;
    const serial = draft.serial.trim();
    if (serial === "") return setError("Falta el número de serie.");
    if (draft.analyzerType.trim() === "") return setError("Falta el tipo de equipo.");
    setSaving(true);
    setError(null);
    try {
      await repo.save(serial, inputOf(draft));
      setDraft(null);
      await refresh();
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setSaving(false);
    }
  };

  const togglePoll = async () => {
    if (!status) return;
    setError(null);
    try {
      if (status.pollRunning) await server.stopReception("poll");
      else await server.startReception("poll");
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    }
    await refresh();
  };

  const pollBySerial = new Map((status?.pollDevices ?? []).map((d) => [d.serial, d]));
  const hasPollDevices = list.some((i) => i.connection === "poll");
  const { sorted, sort, toggle: toggleSort } = useSortedRows(list, {
    state: (i) => instrumentState(i, pollBySerial.get(i.serial), status?.pollRunning === true).label,
    serial: (i) => i.serial,
    type: (i) => i.analyzerType,
    alias: (i) => i.alias,
    connection: (i) => CONNECTION_LABEL[i.connection],
    ip: (i) => i.lastIp,
    samples: (i) => i.totalSamples,
    seen: (i) => i.lastSeenAt,
  });

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
      <header style={{ display: "flex", alignItems: "flex-end", gap: 12 }}>
        <div style={{ flex: 1 }}>
          <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Equipos</h1>
          <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
            {list.length} equipo{list.length === 1 ? "" : "s"} en el catálogo
          </p>
        </div>
        <button type="button" onClick={() => { setError(null); setDraft({ ...EMPTY_DRAFT }); }} style={primaryBtn}>
          Agregar equipo
        </button>
      </header>

      {loadError && <ErrorNotice message={`No se pudo actualizar la lista de equipos: ${loadError}`} onRetry={refresh} />}
      {error && <ErrorNotice message={error} onDismiss={() => setError(null)} />}

      {hasPollDevices && status && (
        <div style={{ ...panel, display: "flex", alignItems: "center", gap: 12, fontSize: 12 }}>
          <Dot on={status.pollRunning} />
          <span style={{ flex: 1 }}>
            Consulta a equipos: <strong>{status.pollRunning ? "corriendo" : "detenida"}</strong>
            {status.pollError && <span style={{ color: "var(--red)" }}> · {status.pollError}</span>}
          </span>
          <button type="button" onClick={togglePoll} style={secondaryBtn}>
            {status.pollRunning ? "Detener consulta" : "Iniciar consulta"}
          </button>
        </div>
      )}

      {draft && (
        <InstrumentForm
          draft={draft}
          typeNames={Object.keys(types).sort()}
          saving={saving}
          onChange={setDraft}
          onSave={save}
          onCancel={() => { setDraft(null); setError(null); }}
        />
      )}

      {list.length === 0 ? (
        <div style={{ ...panel, padding: 32, textAlign: "center", color: "var(--fg-muted)", fontSize: 12 }}>
          El catálogo está vacío. Un equipo aparece solo cuando manda datos, o se puede cargar con "Agregar equipo".
        </div>
      ) : (
        <div style={{ ...panel, padding: 0, overflow: "auto" }}>
          <table style={{ width: "100%", borderCollapse: "collapse", fontSize: 12 }}>
            <thead>
              <tr>
                {COLUMNS.map((c) => (
                  <SortHeader key={c.key} label={c.label} sortKey={c.key} sort={sort} onSort={toggleSort} style={thStyle} />
                ))}
                <th scope="col" style={thStyle}><span className="pac-visually-hidden">Acciones</span></th>
              </tr>
            </thead>
            <tbody>
              {sorted.map((inst) => (
                <tr key={inst.serial} style={{ opacity: inst.enabled ? 1 : 0.55 }}>
                  <td style={cellStyle}>
                    <StateCell
                      inst={inst}
                      poll={pollBySerial.get(inst.serial)}
                      pollRunning={status?.pollRunning === true}
                      onEnableReading={() => { setError(null); setDraft(draftOf(inst)); }}
                    />
                  </td>
                  <td style={{ ...cellStyle, fontFamily: MONO }}>{inst.serial}</td>
                  <td style={cellStyle}>{inst.analyzerType}</td>
                  <td style={cellStyle}>{inst.alias ?? <span style={{ color: "var(--fg-dim)" }}>(sin alias)</span>}</td>
                  <td style={cellStyle}>{CONNECTION_LABEL[inst.connection]}</td>
                  <td style={{ ...cellStyle, fontFamily: MONO }} title={addressText(inst).hint ?? undefined}>
                    {inst.lastIp ?? <span style={{ color: "var(--fg-dim)", fontFamily: "inherit" }}>{addressText(inst).text}</span>}
                  </td>
                  <td style={cellStyle}>{inst.totalSamples}</td>
                  <td style={cellStyle}>{lastSeenText(inst.lastSeenAt)}</td>
                  <td style={{ ...cellStyle, textAlign: "right" }}>
                    <button type="button" aria-label={`Editar el equipo ${inst.serial}`} onClick={() => { setError(null); setDraft(draftOf(inst)); }} style={secondaryBtn}>
                      Editar
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}

// el estado del equipo y, si tiene un resultado esperando con la lectura apagada,
// el acceso para encenderla (abre el formulario, que explica qué implica)
function StateCell({
  inst,
  poll,
  pollRunning,
  onEnableReading,
}: {
  inst: InstrumentOutputDTO;
  poll: PollDeviceStatusDTO | undefined;
  pollRunning: boolean;
  onEnableReading: () => void;
}) {
  const state = instrumentState(inst, poll, pollRunning);
  return (
    // el acceso va debajo del texto: al lado, la tabla no entraba en el ancho de la pantalla
    <span style={{ display: "inline-flex", flexDirection: "column", alignItems: "flex-start", gap: 2 }}>
      <InstrumentStateBadge state={state} />
      {state.readingOff && (
        <button type="button" onClick={onEnableReading} style={{ ...linkBtn, marginLeft: 14 }}
          aria-label={`Encender la lectura de resultados del equipo ${inst.serial}`}>
          encender la lectura…
        </button>
      )}
    </span>
  );
}

function InstrumentForm({
  draft,
  typeNames,
  saving,
  onChange,
  onSave,
  onCancel,
}: {
  draft: Draft;
  typeNames: string[];
  saving: boolean;
  onChange: (d: Draft) => void;
  onSave: () => void;
  onCancel: () => void;
}) {
  const isNew = draft.editingSerial === null;
  const set = <K extends keyof Draft>(key: K, value: Draft[K]) => onChange({ ...draft, [key]: value });

  return (
    <form
      style={{ ...panel, display: "grid", gridTemplateColumns: "repeat(auto-fit, minmax(220px, 1fr))", gap: 12 }}
      onSubmit={(e) => { e.preventDefault(); onSave(); }}
    >
      <h2 style={{ gridColumn: "1 / -1", margin: 0, fontSize: 14 }}>
        {isNew ? "Agregar equipo" : `Editar ${draft.serial}`}
      </h2>

      <Field label="Número de serie" id="inst-serial">
        <input id="inst-serial" style={inputStyle} value={draft.serial} disabled={!isNew}
          onChange={(e) => set("serial", e.target.value)} />
      </Field>

      <Field label="Tipo de equipo" id="inst-type">
        <input id="inst-type" style={inputStyle} list="inst-type-options" value={draft.analyzerType}
          onChange={(e) => set("analyzerType", e.target.value)} />
        <datalist id="inst-type-options">
          {typeNames.map((t) => <option key={t} value={t} />)}
        </datalist>
      </Field>

      <Field label="Alias" id="inst-alias">
        <input id="inst-alias" style={inputStyle} value={draft.alias} onChange={(e) => set("alias", e.target.value)} />
      </Field>

      <Field label="Cómo entrega los resultados" id="inst-connection">
        <select id="inst-connection" style={inputStyle} value={draft.connection}
          onChange={(e) => set("connection", e.target.value as InstrumentConnection)}>
          {(Object.keys(CONNECTION_LABEL) as InstrumentConnection[]).map((c) => (
            <option key={c} value={c}>{CONNECTION_LABEL[c]}</option>
          ))}
        </select>
      </Field>

      <Field label="Dirección IP" id="inst-ip">
        <input id="inst-ip" style={inputStyle} value={draft.ip} placeholder="192.168.1.20"
          onChange={(e) => set("ip", e.target.value)} />
      </Field>

      <Field label="Notas" id="inst-notes">
        <input id="inst-notes" style={inputStyle} value={draft.notes} onChange={(e) => set("notes", e.target.value)} />
      </Field>

      {draft.connection === "poll" && (
        <>
          <Field label="Puerto del equipo" id="inst-poll-port">
            <input id="inst-poll-port" style={inputStyle} inputMode="numeric" value={draft.pollPort}
              onChange={(e) => set("pollPort", e.target.value)} />
          </Field>
          <Field label="Preguntar cada (milisegundos)" id="inst-poll-interval">
            <input id="inst-poll-interval" style={inputStyle} inputMode="numeric" value={draft.pollIntervalMs}
              onChange={(e) => set("pollIntervalMs", e.target.value)} />
          </Field>
          <label style={{ gridColumn: "1 / -1", display: "flex", gap: 8, alignItems: "flex-start", fontSize: 12 }}>
            <input type="checkbox" checked={draft.pollReadResults}
              onChange={(e) => set("pollReadResults", e.target.checked)} />
            <span>
              Leer los resultados del equipo.
              <span style={{ display: "block", color: "var(--amber)" }}>
                Al leer un resultado, el equipo lo da por entregado: otro programa que lo esté esperando no lo va a
                recibir. Con esta opción apagada solo se consulta el estado.
              </span>
            </span>
          </label>
        </>
      )}

      <label style={{ gridColumn: "1 / -1", display: "flex", gap: 8, alignItems: "center", fontSize: 12 }}>
        <input type="checkbox" checked={draft.enabled} onChange={(e) => set("enabled", e.target.checked)} />
        Habilitado (de un equipo deshabilitado se guardan los mensajes, pero no se crean muestras)
      </label>

      <div style={{ gridColumn: "1 / -1", display: "flex", gap: 8, justifyContent: "flex-end" }}>
        <button type="button" onClick={onCancel} style={secondaryBtn}>Cancelar</button>
        <button type="submit" disabled={saving} style={primaryBtn}>{saving ? "Guardando…" : "Guardar"}</button>
      </div>
    </form>
  );
}

function Field({ label, id, children }: { label: string; id: string; children: React.ReactNode }) {
  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 4 }}>
      <label htmlFor={id} style={{ fontSize: 11, color: "var(--fg-muted)" }}>{label}</label>
      {children}
    </div>
  );
}

function Dot({ on }: { on: boolean }) {
  return (
    <span
      aria-hidden="true"
      style={{
        width: 8,
        height: 8,
        borderRadius: "50%",
        display: "inline-block",
        background: on ? "var(--green)" : "var(--fg-dim)",
      }}
    />
  );
}

// un equipo cargado a mano que todavía no se vio nunca tiene la fecha en el origen del tiempo
function lastSeenText(iso: string): string {
  if (new Date(iso).getTime() <= 0) return "nunca";
  return formatDateTime(iso);
}

const MONO = "ui-monospace, SF Mono, Consolas, monospace";

const panel: React.CSSProperties = {
  background: "var(--bg-elev-2)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius)",
  padding: 16,
};

const thStyle: React.CSSProperties = {
  textAlign: "left",
  padding: "10px 12px",
  fontSize: 11,
  fontWeight: 500,
  color: "var(--fg-muted)",
  borderBottom: "1px solid var(--border)",
  whiteSpace: "nowrap",
};

const cellStyle: React.CSSProperties = {
  padding: "10px 12px",
  borderBottom: "1px solid var(--border)",
  whiteSpace: "nowrap",
};

const inputStyle: React.CSSProperties = {
  background: "var(--bg-elev-1)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  color: "var(--fg)",
  padding: "6px 8px",
  fontSize: 12,
};

const secondaryBtn: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  color: "var(--fg)",
  padding: "5px 12px",
  fontSize: 12,
  cursor: "pointer",
};

// un botón con aspecto de enlace, para una acción al lado de un texto
const linkBtn: React.CSSProperties = {
  background: "none",
  border: "none",
  padding: 0,
  color: "var(--accent)",
  fontSize: 12,
  textDecoration: "underline",
  cursor: "pointer",
};

const primaryBtn: React.CSSProperties = {
  ...secondaryBtn,
  background: "var(--accent)",
  borderColor: "var(--accent)",
  color: onAccent,
};
