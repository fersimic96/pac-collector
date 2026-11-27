import { useEffect, useRef } from "react";
import type { SortState } from "@/adapters/ui/sorting";

// Aviso de error que NO reemplaza la pantalla: va arriba del contenido, que
// sigue visible con lo último que se cargó, y ofrece reintentar.
export function ErrorNotice({
  message,
  onRetry,
  onDismiss,
}: {
  message: string;
  onRetry?: () => void;
  onDismiss?: () => void;
}) {
  return (
    <div
      role="alert"
      style={{
        display: "flex",
        alignItems: "center",
        gap: 12,
        padding: "8px 12px",
        border: "1px solid var(--red)",
        borderRadius: "var(--radius-sm)",
        background: "var(--bg-elev-2)",
        color: "var(--red)",
        fontSize: 12,
      }}
    >
      <span style={{ flex: 1 }}>{message}</span>
      {onRetry && (
        <button type="button" onClick={onRetry} style={noticeBtn}>
          Reintentar
        </button>
      )}
      {onDismiss && (
        <button type="button" onClick={onDismiss} aria-label="Cerrar el aviso" style={noticeBtn}>
          ×
        </button>
      )}
    </div>
  );
}

const noticeBtn: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "3px 10px",
  color: "var(--fg)",
  fontSize: 11,
};

// Encabezado de una columna que se puede ordenar. Es un botón de verdad
// (funciona con teclado) y le dice al lector de pantalla cómo está ordenada.
export function SortHeader({
  label,
  sortKey,
  sort,
  onSort,
  style,
}: {
  label: string;
  // sin clave, la columna no se puede ordenar y queda como texto
  sortKey?: string;
  sort: SortState | null;
  onSort: (key: string) => void;
  style?: React.CSSProperties;
}) {
  if (!sortKey) {
    return (
      <th scope="col" style={style}>
        {label}
      </th>
    );
  }
  const active = sort?.key === sortKey;
  return (
    <th scope="col" style={style} aria-sort={active ? (sort.descending ? "descending" : "ascending") : "none"}>
      <button
        type="button"
        onClick={() => onSort(sortKey)}
        title={`Ordenar por ${label}`}
        style={{
          font: "inherit",
          color: active ? "var(--fg)" : "inherit",
          textTransform: "inherit",
          letterSpacing: "inherit",
          padding: 0,
          display: "inline-flex",
          alignItems: "center",
          gap: 4,
        }}
      >
        {label}
        <span aria-hidden="true" style={{ opacity: active ? 1 : 0.35 }}>
          {active ? (sort.descending ? "▼" : "▲") : "↕"}
        </span>
      </button>
    </th>
  );
}

// Ventana emergente accesible. Usa el diálogo del navegador, que ya resuelve
// lo que faltaba: toma el foco al abrirse, no deja salir con Tab, cierra con
// Escape y devuelve el foco a donde estaba.
export function Dialog({
  title,
  onClose,
  children,
}: {
  title: string;
  onClose: () => void;
  children: React.ReactNode;
}) {
  const ref = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    if (!dialog.open) {
      // showModal no existe en el entorno de los tests
      if (typeof dialog.showModal === "function") dialog.showModal();
      else dialog.setAttribute("open", "");
    }
    return () => {
      if (dialog.open && typeof dialog.close === "function") dialog.close();
    };
  }, []);

  return (
    <dialog
      ref={ref}
      aria-label={title}
      onCancel={(e) => {
        // Escape: se cierra por el camino de siempre, para que la pantalla se entere
        e.preventDefault();
        onClose();
      }}
      className="pac-dialog"
    >
      <h2 style={{ margin: "0 0 6px", fontSize: 15, fontWeight: 600 }}>{title}</h2>
      {children}
    </dialog>
  );
}
