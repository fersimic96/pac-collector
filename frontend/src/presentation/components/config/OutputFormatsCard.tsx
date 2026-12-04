// Pantalla de Configuración: qué archivos se generan por cada muestra.
import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import { Card, Row, Switch } from "@/presentation/components/common/FormControls";

export function OutputFormatsCard({
  config,
  updateOutputFormats,
}: {
  config: AppConfigDTO;
  updateOutputFormats: (patch: Partial<AppConfigDTO["outputFormats"]>) => void;
}) {
  return (
    <Card title="Formatos de salida — qué archivos generar por cada muestra">
      <Row label="JSON crudo (auditoría)">
        <Switch
          checked={config.outputFormats.writeJson}
          onChange={(v) => updateOutputFormats({ writeJson: v })}
          hint="Backup byte-a-byte del equipo. Re-procesable. Recomendado dejar ON."
        />
      </Row>
      <Row label="TXT formato LIMS clásico (key;value;)">
        <Switch
          checked={config.outputFormats.writeLimsTxt}
          onChange={(v) => updateOutputFormats({ writeLimsTxt: v })}
          hint="Formato clásico Key;Value para sistemas LIMS"
        />
      </Row>
      <Row label="TXT legible (humano)">
        <Switch
          checked={config.outputFormats.writeLegibleTxt}
          onChange={(v) => updateOutputFormats({ writeLegibleTxt: v })}
          hint="Reporte agrupado en español con descripciones"
        />
      </Row>
      <Row label="CSV curva de destilación">
        <Switch
          checked={config.outputFormats.writeCurveCsv}
          onChange={(v) => updateOutputFormats({ writeCurveCsv: v })}
          hint="2 columnas (% recuperado, °C). Solo se genera si la muestra tiene curva."
        />
      </Row>
      <Row label="master.csv por equipo (1 fila/muestra)">
        <Switch
          checked={config.outputFormats.writeMasterCsv}
          onChange={(v) => updateOutputFormats({ writeMasterCsv: v })}
        />
      </Row>
      <Row label="master.csv global (consolidado)">
        <Switch
          checked={config.outputFormats.writeGlobalMasterCsv}
          onChange={(v) => updateOutputFormats({ writeGlobalMasterCsv: v })}
          hint="Un solo master.csv con las muestras de todos los equipos"
        />
      </Row>
      <Row label="Espejar a carpeta Recientes">
        <Switch
          checked={config.outputFormats.mirrorToRecent}
          onChange={(v) => updateOutputFormats({ mirrorToRecent: v })}
          hint="Además del archivo histórico, copia los archivos a la carpeta de recientes"
        />
      </Row>
    </Card>
  );
}
