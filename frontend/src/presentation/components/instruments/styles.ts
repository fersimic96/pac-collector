// Estilos que comparten las piezas de la pantalla de Equipos.
import { onAccent } from "@/design-tokens/colors";

export const MONO = "ui-monospace, SF Mono, Consolas, monospace";

export const panel: React.CSSProperties = {
  background: "var(--bg-elev-2)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius)",
  padding: 16,
};

export const thStyle: React.CSSProperties = {
  textAlign: "left",
  padding: "10px 12px",
  fontSize: 11,
  fontWeight: 500,
  color: "var(--fg-muted)",
  borderBottom: "1px solid var(--border)",
  whiteSpace: "nowrap",
};

export const cellStyle: React.CSSProperties = {
  padding: "10px 12px",
  borderBottom: "1px solid var(--border)",
  whiteSpace: "nowrap",
};

export const inputStyle: React.CSSProperties = {
  background: "var(--bg-elev-1)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  color: "var(--fg)",
  padding: "6px 8px",
  fontSize: 12,
};

export const secondaryBtn: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  color: "var(--fg)",
  padding: "5px 12px",
  fontSize: 12,
  cursor: "pointer",
};

// un botón con aspecto de enlace, para una acción al lado de un texto
export const linkBtn: React.CSSProperties = {
  background: "none",
  border: "none",
  padding: 0,
  color: "var(--accent)",
  fontSize: 12,
  textDecoration: "underline",
  cursor: "pointer",
};

export const primaryBtn: React.CSSProperties = {
  ...secondaryBtn,
  background: "var(--accent)",
  borderColor: "var(--accent)",
  color: onAccent,
};
