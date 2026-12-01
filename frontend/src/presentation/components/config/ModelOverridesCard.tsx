// Pantalla de Configuración: por cada modelo de equipo, si muestra la clave y la unidad distinto de lo general.
import type { AppConfigDTO, InstrumentSettingsDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";
import { Card, Row, RowSelect, inputStyle } from "@/presentation/components/common/FormControls";

export function ModelOverridesCard({
  plugins,
  config,
  updateInstrument,
}: {
  plugins: PluginOutputDTO[];
  config: AppConfigDTO;
  updateInstrument: (type: string, patch: Partial<InstrumentSettingsDTO>) => void;
}) {
  return (
    <Card title="Equipos — Configuración por modelo">
      {plugins.map((p) => {
        const type = p.supportedTypes[0];
        const inst = config.instruments[type];
        if (!inst) return null;
        return (
          <details
            key={type}
            style={{
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              padding: "10px 12px",
              marginBottom: 8,
            }}
          >
            <summary style={{ cursor: "pointer", display: "flex", alignItems: "center", gap: 10 }}>
              <strong style={{ fontSize: 13 }}>{p.displayName}</strong>
              <span style={{ fontSize: 11, color: "var(--fg-muted)" }}>{type}</span>
            </summary>
            <div style={{ marginTop: 12, display: "flex", flexDirection: "column", gap: 8 }}>
              <p style={{ margin: 0, fontSize: 11, color: "var(--fg-muted)" }}>
                Las carpetas destino se configuran arriba en{" "}
                <strong>“Salidas para automatización (hot folders)”</strong>{" "}
              por equipo y serial. Acá quedan sólo overrides de formato. Para dejar de procesar un
                modelo, deshabilitá su plugin en <strong>Plugins</strong>; para un equipo puntual,
                en <strong>Equipos</strong>.
              </p>
              <Row label="Override ShowKey (override del global)">
                <RowSelect
                  value={inst.showKey === null ? "" : inst.showKey ? "true" : "false"}
                  onChange={(e) => {
                    const v = e.currentTarget.value;
                    updateInstrument(type, {
                      showKey: v === "" ? null : v === "true",
                    });
                  }}
                  style={{ ...inputStyle, width: 140 }}
                >
                  <option value="">(usar global: {String(config.general.showKey)})</option>
                  <option value="true">true</option>
                  <option value="false">false</option>
                </RowSelect>
              </Row>
              <Row label="Override ShowUnit">
                <RowSelect
                  value={inst.showUnit === null ? "" : inst.showUnit ? "true" : "false"}
                  onChange={(e) => {
                    const v = e.currentTarget.value;
                    updateInstrument(type, {
                      showUnit: v === "" ? null : v === "true",
                    });
                  }}
                  style={{ ...inputStyle, width: 140 }}
                >
                  <option value="">(usar global: {String(config.general.showUnit)})</option>
                  <option value="true">true</option>
                  <option value="false">false</option>
                </RowSelect>
              </Row>
            </div>
          </details>
        );
      })}
    </Card>
  );
}
