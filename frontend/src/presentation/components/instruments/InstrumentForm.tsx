// Pantalla de Equipos: el formulario para agregar un equipo a mano o cambiar sus datos.
import type { InstrumentConnection } from "@/domain/outputDTO/InstrumentOutputDTO";
import { CONNECTION_LABEL, type Draft } from "@/presentation/components/instruments/draft";
import { inputStyle, panel, primaryBtn, secondaryBtn } from "@/presentation/components/instruments/styles";

export function InstrumentForm({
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
          <label style={{ gridColumn: "1 / -1", display: "flex", gap: 8, alignItems: "flex-start", fontSize: 12 }}>
            <input type="checkbox" checked={draft.pollReadResults && draft.pollAckResults} disabled={!draft.pollReadResults}
              onChange={(e) => set("pollAckResults", e.target.checked)} />
            <span>
              Confirmarle al equipo cada resultado guardado (solo OptiFlash).
              <span style={{ display: "block", color: "var(--amber)" }}>
                El OptiFlash ofrece siempre el mismo resultado hasta que se le confirma. Al confirmarlo pasa al
                siguiente, y ese resultado ya no le llega a IRIS. Encender solo cuando el equipo deje de usarse con IRIS.
                En los demás equipos esta opción no hace nada.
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
