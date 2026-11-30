// Panel: el recuadro con título, y el cartel de "todavía no hay nada".

export function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <h2 style={{ margin: "0 0 12px", fontSize: 13, fontWeight: 500, color: "var(--fg)" }}>
        {title}
      </h2>
      {children}
    </div>
  );
}

export function Empty({ text, hint }: { text: string; hint?: string }) {
  return (
    <div
      style={{
        padding: "24px 8px",
        textAlign: "center",
        color: "var(--fg-muted)",
        fontSize: 12,
      }}
    >
      <div>{text}</div>
      {hint && <div style={{ marginTop: 6, color: "var(--fg-dim)", fontSize: 11 }}>{hint}</div>}
    </div>
  );
}
