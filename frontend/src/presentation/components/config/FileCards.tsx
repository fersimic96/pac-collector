// Pantalla de Configuración: cómo se escriben los archivos de salida (delimitador, fin de línea, clave y unidad)
// y cómo se arma su nombre.
import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import { Card, Hint, Row, RowInput, RowSelect, Switch, inputStyle } from "@/presentation/components/common/FormControls";

export function FileFormatCard({ config, updateGeneral }: { config: AppConfigDTO; updateGeneral: (patch: Partial<AppConfigDTO["general"]>) => void }) {
  return (
    <Card title="General — Formato de archivos de salida">
      <Row label="Delimitador entre campos">
        <RowInput
          value={config.general.delimiter}
          onChange={(e) => updateGeneral({ delimiter: e.currentTarget.value })}
          maxLength={4}
          style={{ ...inputStyle, width: 80, fontFamily: "ui-monospace, monospace" }}
        />
        <Hint>De fábrica: <code>;</code> · Para tabulación escribí la palabra <code>TAB</code></Hint>
      </Row>
      <Row label="Fin de línea (EOL)">
        <RowSelect
          value={config.general.eol}
          onChange={(e) => updateGeneral({ eol: e.currentTarget.value })}
          style={{ ...inputStyle, width: 140 }}
        >
          <option value="<none>">{"<none>"}</option>
          <option value="CR">CR</option>
          <option value="LF">LF</option>
          <option value="CR-LF">CR-LF</option>
        </RowSelect>
      </Row>
      <Row label="Mostrar clave del campo (key)">
        <Switch
          checked={config.general.showKey}
          onChange={(v) => updateGeneral({ showKey: v })}
          hint="Si está OFF, el output solo contiene valores"
        />
      </Row>
      <Row label="Mostrar unidad de medida">
        <Switch
          checked={config.general.showUnit}
          onChange={(v) => updateGeneral({ showUnit: v })}
          hint="Agrega 'unit' entre key y value"
        />
      </Row>
    </Card>
  );
}

export function FileNamingCard({ config, updateGeneral }: { config: AppConfigDTO; updateGeneral: (patch: Partial<AppConfigDTO["general"]>) => void }) {
  return (
    <Card title="Naming de archivos">
      <Row label="Incluir N° de serie del analizador">
        <Switch
          checked={config.general.showAnalyzerSn}
          onChange={(v) => updateGeneral({ showAnalyzerSn: v })}
        />
      </Row>
      <Row label="Incluir SampleID">
        <Switch
          checked={config.general.showSampleId}
          onChange={(v) => updateGeneral({ showSampleId: v })}
        />
      </Row>
      <Row label="Incluir hora de inicio">
        <Switch
          checked={config.general.showStartTime}
          onChange={(v) => updateGeneral({ showStartTime: v })}
        />
      </Row>
      <Row label="">
        <span style={{ fontSize: 11, color: "var(--fg-muted)" }}>
          Ejemplo: <code style={{ color: "var(--fg)" }}>2125_29_20260425_1445.txt</code>
        </span>
      </Row>
      <Row label="">
        <span style={{ fontSize: 11, color: "var(--fg-muted)" }}>
          El archivo de LIMS de un OptiDist no usa estas opciones: se llama como la muestra, igual que en IRIS.
          Ejemplo: <code style={{ color: "var(--fg)" }}>1009602.txt</code>
        </span>
      </Row>
    </Card>
  );
}
