// Pantalla de Muestras: la tabla, con sus columnas y el orden.
import { type SortState } from "@/adapters/ui/sorting";
import type { SampleSortKey } from "@/application/inputDTO/SampleFiltersInputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { primaryResultText } from "@/domain/entities/SampleResult";
import { Correction } from "@/domain/entities/Correction";
import { CorrectionBadge } from "@/presentation/components/common/CorrectionBadge";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { SortHeader } from "@/presentation/components/common/Feedback";
import { formatDateTime } from "@/adapters/ui/dates";

// columnas de la tabla. Las que tienen clave se ordenan en el backend, sobre TODAS
// las muestras y no solo sobre la página que se ve. "Resultado" no tiene: depende
// del tipo de equipo y no es una columna de la base.
const COLUMNS: Array<{ label: string; sortKey?: SampleSortKey }> = [
  { label: "Recibido", sortKey: "received" },
  { label: "Equipo", sortKey: "serial" },
  { label: "Muestra", sortKey: "sample" },
  { label: "Operador", sortKey: "operator" },
  { label: "Programa", sortKey: "program" },
  { label: "Resultado" },
];

export function SampleTable({
  items,
  selectedUuid,
  onSelect,
  sort,
  onSort,
}: {
  items: SampleOutputDTO[];
  selectedUuid: string | null;
  onSelect: (uuid: string | null) => void;
  sort: SortState;
  onSort: (key: string) => void;
}) {
  const types = useInstrumentTypes();
  return (
    <div style={{ overflow: "auto", flex: 1 }}>
      <table style={{ width: "100%", borderCollapse: "collapse", fontSize: 12 }}>
        <thead>
          <tr>
            {COLUMNS.map((c) => (
              <SortHeader
                key={c.label}
                label={c.label}
                sortKey={c.sortKey}
                sort={sort}
                onSort={onSort}
                style={{
                  textAlign: "left",
                  padding: "10px 12px",
                  borderBottom: "1px solid var(--border)",
                  fontSize: 11,
                  fontWeight: 500,
                  color: "var(--fg-muted)",
                  position: "sticky",
                  top: 0,
                  background: "var(--bg-elev-2)",
                }}
              />
            ))}
          </tr>
        </thead>
        <tbody>
          {items.map((s) => {
            const active = s.uuid === selectedUuid;
            const received = formatDateTime(s.receivedAt);
            return (
              <tr
                key={s.uuid}
                // el clic en cualquier parte de la fila es una comodidad para el mouse;
                // con teclado se usa el botón de la primera celda
                onClick={() => onSelect(active ? null : s.uuid)}
                style={{
                  cursor: "pointer",
                  background: active ? "var(--bg-elev-3)" : "transparent",
                  transition: "background 80ms ease",
                }}
                onMouseEnter={(e) => {
                  if (!active) (e.currentTarget.style.background = "var(--bg-elev-3)");
                }}
                onMouseLeave={(e) => {
                  if (!active) (e.currentTarget.style.background = "transparent");
                }}
              >
                <Td>
                  <button
                    type="button"
                    className="pac-row-button"
                    aria-pressed={active}
                    aria-label={`${active ? "Cerrar" : "Ver"} el detalle de la muestra ${s.sampleIdentifier}, recibida ${received}`}
                    onClick={(e) => {
                      e.stopPropagation();
                      onSelect(active ? null : s.uuid);
                    }}
                  >
                    {received}
                  </button>
                </Td>
                <Td mono>{s.serial} · {s.analyzerType}</Td>
                <Td>{s.sampleIdentifier}</Td>
                <Td>{s.operator ?? "—"}</Td>
                <Td>{s.program ?? "—"}</Td>
                <Td mono>
                  {/* el resultado es el que se informa: el corregido, si la muestra lo tiene */}
                  {primaryResultText(Correction.reported(s), types[s.analyzerType])}
                  {s.correction && (
                    <>
                      {" "}
                      <CorrectionBadge status={s.correction.status} title={s.correction.reason ?? undefined} />
                    </>
                  )}
                </Td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function Td({ children, mono }: { children: React.ReactNode; mono?: boolean }) {
  return (
    <td
      style={{
        padding: "8px 12px",
        borderBottom: "1px solid var(--border)",
        fontFamily: mono ? "ui-monospace, SF Mono, Consolas, monospace" : undefined,
        whiteSpace: "nowrap",
      }}
    >
      {children}
    </td>
  );
}
