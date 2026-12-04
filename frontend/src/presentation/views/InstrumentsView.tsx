import { useEffect, useState } from "react";
import { instruments as repo, server } from "@/adapters/ui/services";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { ServerStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import { errorText } from "@/adapters/ui/useLoad";
import { useSortedRows } from "@/adapters/ui/sorting";
import { ErrorNotice, SortHeader } from "@/presentation/components/common/Feedback";
import { addressText, instrumentState } from "@/adapters/ui/instrumentState";
import { CONNECTION_LABEL, type Draft, EMPTY_DRAFT, draftOf, inputOf } from "@/presentation/components/instruments/draft";
import { Dot, StateCell, lastSeenText } from "@/presentation/components/instruments/TableCells";
import { InstrumentForm } from "@/presentation/components/instruments/InstrumentForm";
import { MONO, cellStyle, panel, primaryBtn, secondaryBtn, thStyle } from "@/presentation/components/instruments/styles";

// El catálogo de equipos: los que el programa descubrió porque mandaron algo y
// los que se cargan a mano. Acá se dan de alta, se editan y se habilitan.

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
