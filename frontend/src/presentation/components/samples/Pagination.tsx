// Pantalla de Muestras: los botones de página de abajo de la tabla.
import { btnStyle } from "@/presentation/components/samples/styles";

export function Pagination({
  offset,
  limit,
  total,
  onChange,
}: {
  offset: number;
  limit: number;
  total: number;
  onChange: (o: number) => void;
}) {
  const page = Math.floor(offset / limit) + 1;
  const totalPages = Math.max(1, Math.ceil(total / limit));
  return (
    <div
      style={{
        padding: 8,
        display: "flex",
        gap: 8,
        alignItems: "center",
        justifyContent: "flex-end",
        borderTop: "1px solid var(--border)",
        fontSize: 11,
        color: "var(--fg-muted)",
      }}
    >
      <button type="button" onClick={() => onChange(Math.max(0, offset - limit))} disabled={offset === 0} style={btnStyle}>
        ← anterior
      </button>
      <span>
        {page} / {totalPages}
      </span>
      <button
        type="button"
        onClick={() => onChange(offset + limit)}
        disabled={offset + limit >= total}
        style={btnStyle}
      >
        siguiente →
      </button>
    </div>
  );
}
