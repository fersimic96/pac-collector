// Pantalla de Muestras: las piezas con las que se arma el detalle de una muestra
// (secciones, renglones "nombre: valor", resultados según el tipo de equipo, datos adicionales).
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { resultRows } from "@/domain/entities/SampleResult";

export function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div style={{ marginBottom: 16 }}>
      <div
        style={{
          fontSize: 11,
          fontWeight: 500,
          color: "var(--fg-muted)",
          textTransform: "uppercase",
          letterSpacing: 0.5,
          marginBottom: 8,
        }}
      >
        {title}
      </div>
      {children}
    </div>
  );
}

export function KV({ label, value }: { label: string; value: string }) {
  return (
    <div style={{ display: "flex", justifyContent: "space-between", padding: "4px 0", fontSize: 12 }}>
      <span style={{ color: "var(--fg-muted)" }}>{label}</span>
      <span style={{ fontFamily: "ui-monospace, SF Mono, Consolas, monospace" }}>{value}</span>
    </div>
  );
}

export function ResultsByType({ sample, type }: { sample: SampleOutputDTO; type: InstrumentTypeOutputDTO | undefined }) {
  // qué mostrar lo dice la descripción del tipo de equipo que entrega el backend
  if (!type) {
    return (
      <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>
        No hay un plugin que describa el tipo <code>{sample.analyzerType}</code>. Los datos están abajo, en "Datos adicionales".
      </div>
    );
  }
  return <KVList rows={resultRows(sample, type)} />;
}

function KVList({ rows }: { rows: Array<[string, string | null]> }) {
  const visible = rows.filter(([, v]) => v != null && v !== "");
  if (visible.length === 0) {
    return <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Sin datos.</div>;
  }
  return (
    <>
      {visible.map(([k, v]) => (
        <KV key={k} label={k} value={v as string} />
      ))}
    </>
  );
}

export function ExtraFields({ extra, units, skip }: { extra: Record<string, string>; units: Record<string, string>; skip: Set<string> }) {
  // no se repiten los campos que ya se mostraron como resultado, ni la curva en crudo
  const SKIP = new Set([...skip, "hpgl_curve"]);
  const visible = Object.entries(extra).filter(([k, v]) => !SKIP.has(k) && v !== "");
  if (visible.length === 0) {
    return null;
  }
  return (
    <>
      {visible.map(([k, v]) => (
        // la unidad es la que informó el equipo para ese valor, si informó alguna
        <KV key={k} label={k} value={units[k] ? `${v} ${units[k]}` : v} />
      ))}
    </>
  );
}
