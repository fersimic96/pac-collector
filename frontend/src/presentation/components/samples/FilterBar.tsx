// Pantalla de Muestras: la barra de filtros de arriba (serie, programa, operador).
import { inputStyle } from "@/presentation/components/samples/styles";

export function FilterBar({
  typed,
  onChange,
}: {
  typed: { serial: string; operator: string };
  onChange: (t: { serial: string; operator: string }) => void;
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
    </div>
  );
}
