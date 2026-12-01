// Panel: una de las tarjetas con un número grande de arriba.

export function Stat({
  label,
  value,
  subtitle,
  accent,
  small,
}: {
  label: string;
  value: string | number;
  subtitle?: string;
  accent?: string;
  small?: boolean;
}) {
  return (
    <div
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <div style={{ fontSize: 11, color: "var(--fg-muted)", marginBottom: 6 }}>{label}</div>
      <div
        style={{
          fontSize: small ? 16 : 24,
          fontWeight: 600,
          color: accent ?? "var(--fg)",
          fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
          letterSpacing: -0.5,
        }}
      >
        {value}
      </div>
      {subtitle && (
        <div style={{ fontSize: 11, color: "var(--fg-muted)", marginTop: 4 }}>{subtitle}</div>
      )}
    </div>
  );
}
