// Pantalla de Configuración: el servidor de red (dirección que se anuncia, equipo en línea, arranque, consulta)
// y la recepción por impresión.
import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import { Card, Hint, Row, RowInput, Switch, inputStyle } from "@/presentation/components/common/FormControls";

export function ServerCard({
  config,
  ips,
  updateGeneral,
}: {
  config: AppConfigDTO;
  ips: string[];
  updateGeneral: (patch: Partial<AppConfigDTO["general"]>) => void;
}) {
  return (
    <Card title="Servidor de red">
      <Row label="IP del servidor (la que se anuncia a los equipos)">
        <RowInput
          list="server-ip-options"
          value={config.general.selectedIp ?? ""}
          placeholder="(automático)"
          onChange={(e) => updateGeneral({ selectedIp: e.currentTarget.value.trim() || null })}
          style={{ ...inputStyle, width: 240, fontFamily: "ui-monospace, monospace" }}
        />
        <datalist id="server-ip-options">
          {ips.map((ip) => (
            <option key={ip} value={ip} />
          ))}
        </datalist>
        <Hint>
          Vacío = automático: a cada equipo se le anuncia la dirección de esta máquina por la que se llega a él.
          Se puede elegir una de la lista o escribirla. En Docker hay que escribir la dirección de la PC en la
          red del laboratorio, que no figura en la lista.
        </Hint>
      </Row>
      <Row label="Equipo en línea si avisó hace menos de (segundos)">
        <RowInput
          type="number"
          min={5}
          max={86400}
          value={config.general.onlineThresholdSeconds}
          onChange={(e) => updateGeneral({ onlineThresholdSeconds: Math.max(5, parseInt(e.currentTarget.value) || 60) })}
          style={{ ...inputStyle, width: 80 }}
        />
      </Row>
      <Row label="Auto-start del servidor al abrir">
        <Switch
          checked={config.general.autoStartServer}
          onChange={(v) => updateGeneral({ autoStartServer: v })}
        />
      </Row>
      <Row label="Consultar a los equipos">
        <Switch
          checked={config.general.pollEnabled}
          onChange={(v) => updateGeneral({ pollEnabled: v })}
        />
        <Hint>
          Encendido: el programa llama a los equipos cargados como "Consulta" (OptiDist), y vuelve a hacerlo
          solo cada vez que se abre. Apagado: no los consulta. Es lo mismo que el botón Iniciar / Detener
          consulta de la pantalla Equipos. Que se lean o no los resultados se elige en cada equipo.
        </Hint>
      </Row>
    </Card>
  );
}

export function PrintServerCard({ config, updateGeneral }: { config: AppConfigDTO; updateGeneral: (patch: Partial<AppConfigDTO["general"]>) => void }) {
  return (
    <Card title="Print Server (modo Iris)">
      <Row label="Habilitar print server">
        <Switch
          checked={config.general.printServerEnabled}
          onChange={(v) => updateGeneral({ printServerEnabled: v })}
        />
        <Hint>
          Activar para equipos en modo Iris/Print (e.g. OptiFZP). El equipo apunta su Printer IP
          al server. Por defecto desactivado para no chocar con CUPS en macOS dev.
        </Hint>
      </Row>
      <Row label="Puerto IPP">
        <RowInput
          type="number"
          min={1}
          max={65535}
          value={config.general.printPort}
          onChange={(e) =>
            updateGeneral({
              printPort: Math.max(1, Math.min(65535, parseInt(e.currentTarget.value) || 631)),
            })
          }
          style={{ ...inputStyle, width: 100 }}
        />
        <Hint>Default 631 (IPP). Algunos equipos usan 9100 (JetDirect raw).</Hint>
      </Row>
    </Card>
  );
}
