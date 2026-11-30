// Pantalla de Análisis: en la lista de la izquierda, las muestras de un equipo, para elegir cuáles comparar.
import { type ColorSelection } from "@/adapters/ui/selectionColors";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { formatDate } from "@/adapters/ui/dates";

export function SamplesGroup({
  type,
  samples,
  selection,
  lockedType,
  full,
  onToggle,
}: {
  type: string;
  samples: SampleOutputDTO[];
  selection: ColorSelection;
  lockedType: string | null;
  full: boolean;
  onToggle: (sample: SampleOutputDTO) => void;
}) {
  const otherType = lockedType !== null && lockedType !== type;
  return (
    <div>
      <div
        style={{
          fontSize: 11,
          color: "var(--fg-muted)",
          textTransform: "uppercase",
          letterSpacing: 0.5,
          marginBottom: 6,
          opacity: otherType ? 0.6 : 1,
        }}
      >
        {type} · {samples.length}
      </div>
      <ul style={{ listStyle: "none", padding: 0, margin: 0, display: "flex", flexDirection: "column", gap: 4 }}>
        {samples.map((s) => {
          const color = selection.get(s.uuid) ?? null;
          const isSelected = color !== null;
          // no se puede elegir: es de otro tipo, o ya se llegó al máximo
          const disabled = !isSelected && (otherType || full);
          return (
            <li key={s.uuid}>
              <button
                type="button"
                className="pac-row-button"
                aria-pressed={isSelected}
                disabled={disabled}
                title={
                  disabled
                    ? otherType
                      ? `Solo se comparan muestras del mismo tipo (${lockedType})`
                      : "Ya se eligió el máximo de muestras"
                    : undefined
                }
                onClick={() => onToggle(s)}
                style={{
                  padding: "6px 8px",
                  background: isSelected ? "var(--bg-elev-3)" : "transparent",
                  borderLeft: `3px solid ${color ?? "transparent"}`,
                  borderRadius: 4,
                  fontSize: 12,
                  fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
                }}
              >
                <div style={{ color: "var(--fg)" }}>{s.sampleIdentifier}</div>
                <div style={{ fontSize: 10, color: "var(--fg-muted)" }}>
                  {s.serial} · {formatDate(s.startAt ?? s.receivedAt)}
                </div>
              </button>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
