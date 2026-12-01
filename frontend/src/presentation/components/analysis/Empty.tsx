// Pantalla de Análisis: el cartel que se muestra cuando no hay nada que graficar.

export function Empty({ text, hint }: { text: string; hint?: string }) {
  return (
    <div style={{ padding: 32, textAlign: "center", color: "var(--fg-muted)", fontSize: 12 }}>
      <div>{text}</div>
      {hint && <div style={{ marginTop: 8, color: "var(--fg-dim)", fontSize: 11 }}>{hint}</div>}
    </div>
  );
}
