// Panel: un equipo en la lista de equipos, con su estado.
import type { PollDeviceStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { Instrument } from "@/domain/entities/Instrument";
import { InstrumentStateBadge } from "@/presentation/components/common/InstrumentStateBadge";
import { addressText, instrumentState } from "@/adapters/ui/instrumentState";

// una fila del panel: el mismo estado que muestra la pantalla Equipos
export function InstrumentRow({
  instrument,
  poll,
  pollRunning,
}: {
  instrument: InstrumentOutputDTO;
  poll: PollDeviceStatusDTO | undefined;
  pollRunning: boolean;
}) {
  const state = instrumentState(instrument, poll, pollRunning);
  const address = addressText(instrument);
  return (
    <li
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        padding: 10,
        background: "var(--bg-elev-3)",
        borderRadius: "var(--radius-sm)",
        border: "1px solid var(--border)",
      }}
    >
      <div>
        <div style={{ fontWeight: 500, fontSize: 13 }}>{Instrument.displayName(instrument)}</div>
        <div style={{ fontSize: 11, color: "var(--fg-muted)" }} title={address.hint ?? undefined}>
          {instrument.lastIp ? address.text : `dirección ${address.text === "—" ? "sin cargar" : address.text}`} ·{" "}
          {instrument.totalSamples} muestra{instrument.totalSamples === 1 ? "" : "s"}
        </div>
      </div>
      <div style={{ fontSize: 11 }}>
        <InstrumentStateBadge state={state} />
      </div>
    </li>
  );
}
