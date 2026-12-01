// Las piezas con las que se arma una tarjeta de formulario: la tarjeta, el renglón con su
// etiqueta, el campo de texto, el desplegable, el interruptor y la ayuda.
// Las usan las pantallas de Configuración y de Correcciones.
import React, { createContext, useContext, useId } from "react";

export function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <h3 style={{ margin: "0 0 12px", fontSize: 13, fontWeight: 500 }}>{title}</h3>
      <div style={{ display: "flex", flexDirection: "column", gap: 8 }}>{children}</div>
    </section>
  );
}

// el id del campo de la fila, para que la etiqueta quede asociada a su campo
export const RowIdContext = createContext<string | undefined>(undefined);

export function Row({ label, children }: { label: string; children: React.ReactNode }) {
  const id = useId();
  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "260px 1fr",
        gap: 12,
        alignItems: "center",
        fontSize: 12,
      }}
    >
      {label ? (
        <label htmlFor={id} style={{ color: "var(--fg-muted)" }}>
          {label}
        </label>
      ) : (
        <span />
      )}
      <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
        <RowIdContext.Provider value={id}>{children}</RowIdContext.Provider>
      </div>
    </div>
  );
}

// campo de texto y lista que toman el id de la fila donde están
export function RowInput(props: React.InputHTMLAttributes<HTMLInputElement>) {
  return <input id={useContext(RowIdContext)} {...props} />;
}

export function RowSelect(props: React.SelectHTMLAttributes<HTMLSelectElement>) {
  return <select id={useContext(RowIdContext)} {...props} />;
}

// interruptor: un botón de verdad, que se maneja con teclado y dice su estado
export function Switch({
  checked,
  onChange,
  hint,
}: {
  checked: boolean;
  onChange: (v: boolean) => void;
  hint?: string;
}) {
  const id = useContext(RowIdContext);
  return (
    <span style={{ display: "flex", alignItems: "center", gap: 8 }}>
      <button
        type="button"
        role="switch"
        id={id}
        aria-checked={checked}
        onClick={() => onChange(!checked)}
        style={{
          width: 32,
          height: 18,
          borderRadius: 18,
          background: checked ? "var(--accent)" : "var(--bg-elev-3)",
          border: "1px solid var(--border-strong)",
          position: "relative",
          transition: "background 100ms ease",
          padding: 0,
          flexShrink: 0,
        }}
      >
        <span
          style={{
            position: "absolute",
            top: 1,
            left: checked ? 14 : 1,
            width: 14,
            height: 14,
            borderRadius: "50%",
            background: "white",
            transition: "left 100ms ease",
          }}
        />
      </button>
      <span aria-hidden="true" style={{ fontSize: 11, color: "var(--fg)" }}>{checked ? "ON" : "OFF"}</span>
      {hint && <span style={{ fontSize: 11, color: "var(--fg-dim)" }}>{hint}</span>}
    </span>
  );
}

export function Hint({ children }: { children: React.ReactNode }) {
  return (
    <span style={{ fontSize: 11, color: "var(--fg-dim)" }}>{children}</span>
  );
}

export const inputStyle: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "6px 10px",
  color: "var(--fg)",
  fontSize: 12,
};
