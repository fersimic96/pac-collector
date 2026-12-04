// Pantalla de Configuración: cuánto se conserva en las carpetas de archivos (recientes, histórico, master.csv,
// copias de mensajes no reconocidos).
import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import { Card, Hint, Row, RowInput, RowSelect, inputStyle } from "@/presentation/components/common/FormControls";

export function StorageCard({ config, updateGeneral }: { config: AppConfigDTO; updateGeneral: (patch: Partial<AppConfigDTO["general"]>) => void }) {
  return (
    <Card title="Carpetas de almacenamiento">
      <p style={{ margin: "0 0 8px", fontSize: 11, color: "var(--fg-muted)" }}>
        Las muestras quedan en la base de datos del programa. Los archivos históricos (json, informes,
        curvas, master.csv) se escriben en la subcarpeta <code>db</code> de la carpeta de datos del
        programa, y los recientes en la subcarpeta <code>recent</code>. La carpeta de datos se elige al
        instalar (variable <code>PAC_COLLECTOR_DATA_DIR</code>) y no se cambia desde esta pantalla.
      </p>
      <Row label="Mantener últimas N en Recientes">
        <RowInput
          type="number"
          min={1}
          max={1000}
          value={config.general.recentKeep}
          onChange={(e) =>
            updateGeneral({ recentKeep: Math.max(1, parseInt(e.currentTarget.value) || 50) })
          }
          style={{ ...inputStyle, width: 80 }}
        />
        <Hint>Por cada tipo de archivo, en la carpeta de recientes quedan solo los últimos N.</Hint>
      </Row>
      <Row label="Conservar el histórico (días)">
        <RowInput
          type="number"
          min={0}
          max={36500}
          value={config.general.historyKeepDays}
          onChange={(e) => updateGeneral({ historyKeepDays: Math.max(0, parseInt(e.currentTarget.value) || 0) })}
          style={{ ...inputStyle, width: 80 }}
        />
        <Hint>0 = conservar siempre. Con otro valor, se borran los archivos por muestra más viejos (nunca master.csv ni la base de datos).</Hint>
      </Row>
      <Row label="Partir master.csv">
        <RowSelect
          value={config.general.masterCsvRotation}
          onChange={(e) => updateGeneral({ masterCsvRotation: e.currentTarget.value === "yearly" ? "yearly" : "none" })}
          style={{ ...inputStyle, width: 200 }}
        >
          <option value="none">No: un solo archivo</option>
          <option value="yearly">Sí: un archivo por año</option>
        </RowSelect>
        <Hint>Por año, el archivo pasa a llamarse master-2026.csv. No activar si el LIMS lee siempre master.csv.</Hint>
      </Row>
      <Row label="Copias de mensajes no reconocidos">
        <RowInput
          type="number"
          min={0}
          max={100000}
          value={config.general.unknownKeep}
          onChange={(e) => updateGeneral({ unknownKeep: Math.max(0, parseInt(e.currentTarget.value) || 0) })}
          style={{ ...inputStyle, width: 80 }}
        />
        <Hint>Cuántas copias en archivo quedan por grupo. 0 = sin límite. El mensaje original está siempre en la base.</Hint>
      </Row>
    </Card>
  );
}
