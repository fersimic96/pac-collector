// Pantalla de Muestras: la barra de filtros de arriba (serie, operador y estado de la corrección).
import type { CorrectionStatus } from "@/domain/outputDTO/CorrectionOutputDTO";
import { inputStyle } from "@/presentation/components/samples/styles";

export function FilterBar({
  typed,
  onChange,
  correction,
  onCorrection,
}: {
  typed: { serial: string; operator: string };
  onChange: (t: { serial: string; operator: string }) => void;
  // null = todas
  correction: CorrectionStatus | null;
  onCorrection: (status: CorrectionStatus | null) => void;
}) {
  return (
    <div role="search" style={{ display: "flex", gap: 8 }}>
      <input
        type="search"
        aria-label="Filtrar por número de serie"
        placeholder="Serie contiene…"
        value={typed.serial}
        onChange={(e) => onChange({ ...typed, serial: e.currentTarget.value })}
        style={inputStyle}
      />
      <input
        type="search"
        aria-label="Filtrar por operador"
        placeholder="Operador contiene…"
        value={typed.operator}
        onChange={(e) => onChange({ ...typed, operator: e.currentTarget.value })}
        style={inputStyle}
      />
      <select
        aria-label="Filtrar por corrección"
        value={correction ?? ""}
        onChange={(e) => {
          const v = e.currentTarget.value;
          onCorrection(v === "held" || v === "corrected" || v === "excluded" ? v : null);
        }}
        style={{ ...inputStyle, width: 170 }}
      >
        <option value="">Todas</option>
        <option value="held">Retenidas</option>
        <option value="corrected">Corregidas</option>
        <option value="excluded">No son ensayos</option>
      </select>
    </div>
  );
}
