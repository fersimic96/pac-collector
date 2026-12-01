// Pantalla de Configuración: la tarjeta de salidas para automatización (la carpeta y el formato de cada equipo).
// El panel de adentro es EquipmentRoutePanel; guardar el cambio lo hace la pantalla.
import type { AppConfigDTO, InstrumentRouteDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { Card } from "@/presentation/components/common/FormControls";
import { EquipmentRoutePanel } from "@/presentation/components/config/EquipmentRoutePanel";

export function HotFolderCard({
  instruments,
  config,
  onChange,
  onPickFolder,
}: {
  instruments: InstrumentOutputDTO[];
  config: AppConfigDTO;
  onChange: (serial: string, patch: Partial<InstrumentRouteDTO>) => void;
  onPickFolder: (serial: string, label: string) => void;
}) {
  return (
    <Card title="Salidas para automatización (hot folders)">
      <p style={{ margin: "0 0 12px", fontSize: 11, color: "var(--fg-muted)" }}>
        Lista dinámica de equipos detectados. Cuando un equipo nuevo conecta, aparece
        automáticamente. Por cada equipo elegí formato de salida y carpeta destino —
        cuando llegue una muestra, el archivo se escribe ahí para que una automatización
        (script, tarea programada, LIMS) lo consuma. El histórico completo en DB siempre
        se guarda aparte, independientemente de esta configuración.
      </p>
      {instruments.length === 0 ? (
        <div style={{ color: "var(--fg-dim)", fontSize: 12, padding: "12px 0" }}>
          Ningún equipo detectado todavía. Cuando un equipo PAC mande su
          primer mensaje, aparece acá automáticamente para que le
          asignes carpeta destino.
        </div>
      ) : (
        <EquipmentRoutePanel
          instruments={instruments}
          routes={config.instrumentRoutes ?? {}}
            onChange={onChange}
            onPickFolder={onPickFolder}
        />
      )}
    </Card>
  );
}
