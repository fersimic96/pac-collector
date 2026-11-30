// Estilos que comparten las piezas de la pantalla de Correcciones.
import { onAccent } from "@/design-tokens/colors";

export const MONO = "ui-monospace, SF Mono, Consolas, monospace";

export const primaryBtn: React.CSSProperties = {
  background: "var(--accent)",
  border: "none",
  borderRadius: "var(--radius-sm)",
  padding: "8px 16px",
  color: onAccent,
  fontSize: 12,
  fontWeight: 500,
};

export const secondaryBtn: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "8px 12px",
  color: "var(--fg)",
  fontSize: 12,
};

export const smallBtn: React.CSSProperties = {
  ...secondaryBtn,
  padding: "3px 8px",
  fontSize: 11,
};

export const thStyle: React.CSSProperties = {
  textAlign: "left",
  padding: "6px 8px",
  fontSize: 11,
  fontWeight: 500,
  color: "var(--fg-muted)",
  borderBottom: "1px solid var(--border)",
  whiteSpace: "nowrap",
};

export const tdStyle: React.CSSProperties = {
  padding: "6px 8px",
  borderBottom: "1px solid var(--border)",
  fontSize: 12,
  verticalAlign: "middle",
};

export const cellInput: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "4px 6px",
  color: "var(--fg)",
  fontSize: 12,
  fontFamily: MONO,
};
