// Pantalla de Correcciones: los puntos de muestreo (tanques, líneas) y las formas
// aceptadas de escribir cada uno.
import type { CorrectionDraft } from "@/domain/entities/CorrectionGrid";
import { Card } from "@/presentation/components/common/FormControls";
import { cellInput, smallBtn, tdStyle, thStyle } from "@/presentation/components/corrections/styles";

export function PointsCard({
  draft,
  onAdd,
  onChange,
  onRemove,
}: {
  draft: CorrectionDraft;
  onAdd: () => void;
  onChange: (key: string, patch: Partial<{ id: string; names: string }>) => void;
  onRemove: (key: string) => void;
}) {
  return (
    <Card title="Puntos de muestreo">
      <p style={{ margin: 0, fontSize: 11, color: "var(--fg-muted)" }}>
        En "Se escribe" van las formas en que el operador puede cargarlo, separadas por coma. No importan las
        mayúsculas, los espacios ni los guiones: <code>PB11</code> reconoce también <code>pb 11</code> y{" "}
        <code>PB-11</code>. Si lo que escribió el operador no coincide con ningún punto, o coincide con dos, la
        muestra queda retenida.
      </p>
      {draft.points.length === 0 ? (
        <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Todavía no hay puntos de muestreo.</div>
      ) : (
        <table style={{ borderCollapse: "collapse", width: "100%" }}>
          <thead>
            <tr>
              <th scope="col" style={thStyle}>Punto</th>
              <th scope="col" style={thStyle}>Se escribe</th>
              <th scope="col" style={thStyle}><span className="pac-sr-only">Quitar</span></th>
            </tr>
          </thead>
          <tbody>
            {draft.points.map((p, i) => (
              <tr key={p.key}>
                <td style={{ ...tdStyle, width: 160 }}>
                  <input
                    aria-label={`Identificador del punto ${i + 1}`}
                    value={p.id}
                    placeholder="TK112"
                    onChange={(e) => onChange(p.key, { id: e.currentTarget.value })}
                    style={{ ...cellInput, width: 140 }}
                  />
                </td>
                <td style={tdStyle}>
                  <input
                    aria-label={`Formas de escribir el punto ${p.id || i + 1}`}
                    value={p.names}
                    placeholder="TK112, 112"
                    onChange={(e) => onChange(p.key, { names: e.currentTarget.value })}
                    style={{ ...cellInput, width: "100%", boxSizing: "border-box" }}
                  />
                </td>
                <td style={{ ...tdStyle, width: 70, textAlign: "right" }}>
                  <button type="button" onClick={() => onRemove(p.key)} aria-label={`Quitar el punto ${p.id || i + 1}`} style={smallBtn}>
                    Quitar
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <div>
        <button type="button" onClick={onAdd} style={smallBtn}>
          + Agregar punto
        </button>
      </div>
    </Card>
  );
}
