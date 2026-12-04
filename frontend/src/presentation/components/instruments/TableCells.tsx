// Pantalla de Equipos: celdas de la tabla (el estado, el punto de "en línea", la última vez visto).
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { PollDeviceStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import { InstrumentStateBadge } from "@/presentation/components/common/InstrumentStateBadge";
import { instrumentState } from "@/adapters/ui/instrumentState";
import { formatDateTime } from "@/adapters/ui/dates";
import { linkBtn } from "@/presentation/components/instruments/styles";

// el estado del equipo y, si tiene un resultado esperando con la lectura apagada,
// el acceso para encenderla (abre el formulario, que explica qué implica)
export function StateCell({
  inst,
  poll,
  pollRunning,
  onEnableReading,
}: {
  inst: InstrumentOutputDTO;
  poll: PollDeviceStatusDTO | undefined;
  pollRunning: boolean;
  onEnableReading: () => void;
}) {
  const state = instrumentState(inst, poll, pollRunning);
  return (
    // el acceso va debajo del texto: al lado, la tabla no entraba en el ancho de la pantalla
    <span style={{ display: "inline-flex", flexDirection: "column", alignItems: "flex-start", gap: 2 }}>
      <InstrumentStateBadge state={state} />
      {state.readingOff && (
        <button type="button" onClick={onEnableReading} style={{ ...linkBtn, marginLeft: 14 }}
          aria-label={`Encender la lectura de resultados del equipo ${inst.serial}`}>
          encender la lectura…
        </button>
      )}
    </span>
  );
}

export function Dot({ on }: { on: boolean }) {
  return (
    <span
      aria-hidden="true"
      style={{
        width: 8,
        height: 8,
        borderRadius: "50%",
        display: "inline-block",
        background: on ? "var(--green)" : "var(--fg-dim)",
      }}
    />
  );
}

// un equipo cargado a mano que todavía no se vio nunca tiene la fecha en el origen del tiempo
export function lastSeenText(iso: string): string {
  if (new Date(iso).getTime() <= 0) return "nunca";
  return formatDateTime(iso);
}
