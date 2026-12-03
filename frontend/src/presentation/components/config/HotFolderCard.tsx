// Pantalla de Configuración: la tarjeta de salidas para automatización (la carpeta y el formato de cada equipo).
// El panel de adentro es EquipmentRoutePanel; guardar el cambio lo hace la pantalla.
import type { AppConfigDTO, InstrumentRouteDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { FolderDeliveryNotice, NoticeLine } from "@/adapters/ui/waitingForFolder";
import { Card } from "@/presentation/components/common/FormControls";
import { EquipmentRoutePanel } from "@/presentation/components/config/EquipmentRoutePanel";

export function HotFolderCard({
  instruments,
  config,
  deliveries,
  notices,
  onChange,
  onPickFolder,
}: {
  instruments: InstrumentOutputDTO[];
  config: AppConfigDTO;
  // cómo terminó la última bajada de cada equipo, por número de serie
  deliveries?: Record<string, FolderDeliveryNotice>;
  // lo que contestó el backend al guardar la salida de cada equipo
  notices?: Record<string, NoticeLine[]>;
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
        se guarda aparte, independientemente de esta configuración. Si un equipo mandó
        muestras antes de tener carpeta, quedan esperando y bajan solas cuando la cargás.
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
          deliveries={deliveries}
          notices={notices}
            onChange={onChange}
            onPickFolder={onPickFolder}
        />
      )}
    </Card>
  );
}
