// Pantalla de Muestras: en el detalle, lo que hizo la corrección de valores con la
// muestra. Si quedó RETENIDA, desde acá se le asigna el punto de muestreo: el
// programa recalcula desde los valores del equipo y, si queda corregida, la exporta.
import { useEffect, useState } from "react";
import { corrections, samples as repo } from "@/adapters/ui/services";
import { errorText, isAbort } from "@/adapters/ui/useLoad";
import { Correction } from "@/domain/entities/Correction";
import type { SamplePointDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { CorrectionBadge } from "@/presentation/components/common/CorrectionBadge";
import { KV, Section } from "@/presentation/components/samples/DetailParts";
import { btnStyle, inputStyle } from "@/presentation/components/samples/styles";

export function CorrectionSection({
  sample,
  onReviewed,
}: {
  sample: SampleOutputDTO;
  // la muestra como quedó después de revisarla
  onReviewed: (updated: SampleOutputDTO) => void;
}) {
  const c = sample.correction;
  if (!c) return null;

  return (
    <Section title="Corrección">
      <div style={{ marginBottom: 6 }}>
        <CorrectionBadge status={c.status} />
      </div>

      {c.status === "held" && (
        <div role="alert" style={{ color: "var(--amber)", marginBottom: 8 }}>
          No se exportó: {c.reason ?? "no se pudo corregir con seguridad"}.
        </div>
      )}
      {c.status === "excluded" && <div style={{ color: "var(--fg-muted)", marginBottom: 8 }}>No se exporta: {c.reason}.</div>}

      <KV label="El operador escribió" value={c.samplePointText || "—"} />
      {c.samplePoint && <KV label="Punto de muestreo" value={c.assignedByHand ? `${c.samplePoint} (asignado a mano)` : c.samplePoint} />}
      <KV label="Versión de las reglas" value={String(c.ruleSetVersion)} />

      {c.applied.length > 0 && (
        <table style={{ borderCollapse: "collapse", width: "100%", marginTop: 8, fontSize: 12 }}>
          <thead>
            <tr style={{ color: "var(--fg-muted)", textAlign: "left" }}>
              <th scope="col" style={{ fontWeight: 400, padding: "3px 0" }}>Analito</th>
              <th scope="col" style={{ fontWeight: 400, padding: "3px 0" }}>Valor del equipo</th>
              <th scope="col" style={{ fontWeight: 400, padding: "3px 0" }}>Regla</th>
              <th scope="col" style={{ fontWeight: 400, padding: "3px 0", textAlign: "right" }}>Corregido</th>
            </tr>
          </thead>
          <tbody style={{ fontFamily: "ui-monospace, SF Mono, Consolas, monospace" }}>
            {c.applied.map((a) => (
              <tr key={a.analyte}>
                <td style={{ padding: "3px 0" }}>{a.analyte}</td>
                <td style={{ padding: "3px 0" }}>{a.original}</td>
                <td style={{ padding: "3px 0", color: "var(--fg-muted)" }}>{Correction.ruleText(a)}</td>
                <td style={{ padding: "3px 0", textAlign: "right" }}>{a.corrected}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}

      {c.status === "held" && <AssignPoint sample={sample} onReviewed={onReviewed} />}
    </Section>
  );
}

// elegir el punto de muestreo de una muestra retenida
function AssignPoint({ sample, onReviewed }: { sample: SampleOutputDTO; onReviewed: (updated: SampleOutputDTO) => void }) {
  const [points, setPoints] = useState<SamplePointDTO[] | null>(null);
  const [pointId, setPointId] = useState("");
  const [working, setWorking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // los puntos salen de las reglas vigentes de ese tipo de equipo
  useEffect(() => {
    const controller = new AbortController();
    setPoints(null);
    setPointId("");
    setError(null);
    corrections
      .get(sample.analyzerType, controller.signal)
      .then((rules) => {
        if (!controller.signal.aborted) setPoints(rules?.samplePoint.points ?? []);
      })
      .catch((e: unknown) => {
        if (!controller.signal.aborted && !isAbort(e)) setError(`No se pudieron cargar los puntos de muestreo: ${errorText(e)}`);
      });
    return () => controller.abort();
  }, [sample.uuid, sample.analyzerType]);

  const review = async (point: string | null) => {
    setWorking(true);
    setError(null);
    try {
      onReviewed(await repo.assignSamplePoint(sample.uuid, point));
    } catch (e) {
      setError(errorText(e));
    } finally {
      setWorking(false);
    }
  };

  return (
    <div style={{ marginTop: 12, paddingTop: 10, borderTop: "1px solid var(--border)", display: "flex", flexDirection: "column", gap: 8 }}>
      <label htmlFor="assign-sample-point" style={{ color: "var(--fg-muted)" }}>
        Asignar el punto de muestreo
      </label>
      <div style={{ display: "flex", gap: 8 }}>
        <select
          id="assign-sample-point"
          value={pointId}
          onChange={(e) => setPointId(e.currentTarget.value)}
          disabled={working || points === null}
          style={{ ...inputStyle, flex: 1, width: "auto" }}
        >
          <option value="">{points === null ? "Cargando…" : "Elegir un punto…"}</option>
          {(points ?? []).map((p) => (
            <option key={p.id} value={p.id}>
              {p.id}
            </option>
          ))}
        </select>
        <button type="button" disabled={working || pointId === ""} onClick={() => review(pointId)} style={btnStyle}>
          {working ? "Corrigiendo…" : "Asignar y exportar"}
        </button>
      </div>
      <div style={{ color: "var(--fg-dim)", fontSize: 11 }}>
        Se corrige desde los valores que mandó el equipo y se exporta. Si el punto que falta no está en la lista, se
        agrega en Correcciones y después se toca{" "}
        <button type="button" disabled={working} onClick={() => review(null)} className="pac-link-button">
          volver a evaluar
        </button>
        .
      </div>
      {error && (
        <div role="alert" style={{ color: "var(--red)" }}>
          {error}
        </div>
      )}
    </div>
  );
}
