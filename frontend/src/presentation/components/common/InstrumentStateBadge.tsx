import type { InstrumentStateView, StateTone } from "@/adapters/ui/instrumentState";

// El estado de un equipo: un punto de color y un texto. Lo usan el panel y la
// pantalla Equipos, para que el mismo equipo se vea igual en las dos.

const DOT: Record<StateTone, string> = {
  on: "var(--green)",
  off: "var(--fg-dim)",
  warn: "var(--amber)",
  error: "var(--red)",
  muted: "var(--fg-dim)",
};

const TEXT: Record<StateTone, string> = {
  on: "var(--fg)",
  off: "var(--fg-muted)",
  warn: "var(--amber)",
  error: "var(--red)",
  muted: "var(--fg-muted)",
};

export function InstrumentStateBadge({ state }: { state: InstrumentStateView }) {
  return (
    <span
      title={state.hint ?? undefined}
      style={{ display: "inline-flex", alignItems: "center", gap: 6, color: TEXT[state.tone] }}
    >
      <span
        aria-hidden="true"
        style={{
          width: 8,
          height: 8,
          borderRadius: "50%",
          display: "inline-block",
          flexShrink: 0,
          background: DOT[state.tone],
          boxShadow: state.tone === "on" ? "0 0 6px var(--green)" : "none",
        }}
      />
      {state.label}
    </span>
  );
}
