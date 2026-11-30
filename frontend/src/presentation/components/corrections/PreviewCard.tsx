// Pantalla de Correcciones: la vista previa. Muestra qué harían las reglas que se
// están editando con las últimas muestras guardadas de ese tipo de equipo. No guarda
// ni exporta nada: es para mirar antes de guardar.
import { Correction } from "@/domain/entities/Correction";
import type { CorrectionPreviewDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import { formatDateTime } from "@/adapters/ui/dates";
import { Card } from "@/presentation/components/common/FormControls";
import { CorrectionBadge } from "@/presentation/components/common/CorrectionBadge";
import { MONO, smallBtn, tdStyle, thStyle } from "@/presentation/components/corrections/styles";

export function PreviewCard({
  preview,
  loading,
  stale,
  onRun,
}: {
  preview: CorrectionPreviewDTO | null;
  loading: boolean;
  // true si las reglas cambiaron después de la última vista previa
  stale: boolean;
  onRun: () => void;
}) {
  const held = preview?.samples.filter((s) => s.result.status === "held").length ?? 0;
  return (
    <Card title="Vista previa">
      <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
        <button type="button" onClick={onRun} disabled={loading} style={smallBtn}>
          {loading ? "Calculando…" : "Probar con las últimas muestras"}
        </button>
        <span style={{ fontSize: 11, color: "var(--fg-muted)" }} aria-live="polite">
          {preview === null
            ? "Muestra qué pasaría con las muestras ya guardadas. No guarda ni exporta nada."
            : stale
              ? "Las reglas cambiaron después de esta prueba: volver a probar."
              : `${preview.samples.length} ${preview.samples.length === 1 ? "muestra" : "muestras"} · ${held} quedarían retenidas`}
        </span>
      </div>

      {preview && preview.problems.length > 0 && (
        <ul role="alert" style={{ margin: 0, paddingLeft: 18, color: "var(--amber)", fontSize: 12 }}>
          {preview.problems.map((p) => (
            <li key={p}>{p}</li>
          ))}
        </ul>
      )}

      {preview && preview.samples.length === 0 && (
        <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Todavía no hay muestras guardadas de este tipo de equipo.</div>
      )}

      {preview && preview.samples.length > 0 && (
        <div style={{ overflowX: "auto", opacity: stale ? 0.55 : 1 }}>
          <table style={{ borderCollapse: "collapse", width: "100%" }}>
            <thead>
              <tr>
                <th scope="col" style={thStyle}>Muestra</th>
                <th scope="col" style={thStyle}>Recibida</th>
                <th scope="col" style={thStyle}>Quedaría</th>
                <th scope="col" style={thStyle}>Punto</th>
                <th scope="col" style={thStyle}>Qué pasaría</th>
              </tr>
            </thead>
            <tbody>
              {preview.samples.map((s) => (
                <tr key={s.uuid}>
                  <td style={{ ...tdStyle, fontFamily: MONO, whiteSpace: "nowrap" }}>{s.sampleIdentifier}</td>
                  <td style={{ ...tdStyle, whiteSpace: "nowrap", color: "var(--fg-muted)" }}>{formatDateTime(s.receivedAt)}</td>
                  <td style={tdStyle}><CorrectionBadge status={s.result.status} /></td>
                  <td style={{ ...tdStyle, fontFamily: MONO, whiteSpace: "nowrap" }}>
                    {s.result.samplePoint ?? "—"}
                    {s.result.assignedByHand && <span style={{ color: "var(--fg-muted)", fontFamily: "inherit" }}> (a mano)</span>}
                  </td>
                  <td style={{ ...tdStyle, fontFamily: s.result.status === "corrected" ? MONO : undefined }}>
                    {Correction.summary(s.result)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Card>
  );
}
