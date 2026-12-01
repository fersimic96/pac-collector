// La marca de cómo quedó una muestra con la corrección de valores: retenida,
// corregida o "no es un ensayo". La usan la tabla de Muestras y la vista previa de
// Correcciones.
import { Correction } from "@/domain/entities/Correction";
import type { CorrectionStatus } from "@/domain/outputDTO/CorrectionOutputDTO";

const COLOR: Record<CorrectionStatus, string> = {
  held: "var(--amber)",
  corrected: "var(--green)",
  excluded: "var(--fg-dim)",
};

export function CorrectionBadge({ status, title }: { status: CorrectionStatus; title?: string }) {
  return (
    <span
      title={title}
      style={{
        display: "inline-block",
        padding: "1px 7px",
        border: `1px solid ${COLOR[status]}`,
        borderRadius: 10,
        color: COLOR[status],
        fontSize: 10,
        fontFamily: "inherit",
        whiteSpace: "nowrap",
        verticalAlign: "middle",
      }}
    >
      {Correction.statusLabel(status)}
    </span>
  );
}
