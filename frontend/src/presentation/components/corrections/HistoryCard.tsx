// Pantalla de Correcciones: el historial. Cada vez que se guarda queda una versión
// nueva; las anteriores no se pisan. Sirve para saber qué factor estaba vigente cada
// día, y para volver a cargar una versión anterior en el editor.
import type { CorrectionRuleSetDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import { formatDateTime } from "@/adapters/ui/dates";
import { Card } from "@/presentation/components/common/FormControls";
import { smallBtn, tdStyle, thStyle } from "@/presentation/components/corrections/styles";

export function HistoryCard({
  history,
  onLoad,
}: {
  history: CorrectionRuleSetDTO[];
  onLoad: (version: CorrectionRuleSetDTO) => void;
}) {
  return (
    <Card title="Historial de versiones">
      {history.length === 0 ? (
        <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Este tipo de equipo todavía no tiene reglas guardadas.</div>
      ) : (
        <table style={{ borderCollapse: "collapse", width: "100%" }}>
          <thead>
            <tr>
              <th scope="col" style={thStyle}>Versión</th>
              <th scope="col" style={thStyle}>Guardada</th>
              <th scope="col" style={thStyle}>Estado</th>
              <th scope="col" style={thStyle}>Puntos</th>
              <th scope="col" style={thStyle}>Reglas</th>
              <th scope="col" style={thStyle}><span className="pac-sr-only">Acciones</span></th>
            </tr>
          </thead>
          <tbody>
            {history.map((v, i) => (
              <tr key={v.version}>
                <td style={tdStyle}>
                  {v.version}
                  {i === 0 && <span style={{ color: "var(--green)" }}> · vigente</span>}
                </td>
                <td style={{ ...tdStyle, whiteSpace: "nowrap" }}>{formatDateTime(v.savedAt)}</td>
                <td style={tdStyle}>{v.enabled ? "Activa" : "Apagada"}</td>
                <td style={tdStyle}>{v.samplePoint.points.length}</td>
                <td style={tdStyle}>{v.rules.length}</td>
                <td style={{ ...tdStyle, textAlign: "right" }}>
                  {i > 0 && (
                    <button
                      type="button"
                      onClick={() => onLoad(v)}
                      aria-label={`Cargar la versión ${v.version} en el editor`}
                      title="La carga en el editor. No cambia nada hasta que se guarde."
                      style={smallBtn}
                    >
                      Cargar en el editor
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Card>
  );
}
