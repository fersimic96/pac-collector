

import { useState } from "react";
import { plugins as pluginRepo } from "@/adapters/ui/services";
import { errorText, useLoad } from "@/adapters/ui/useLoad";
import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";
import { ErrorNotice } from "@/presentation/components/common/Feedback";

const KIND_LABEL: Record<string, string> = {
  lims: "Recibe por red",
  print: "Recibe por impresión",
  poll: "Recibe por consulta",
};

export function PluginsView() {
  const { data, error: loadError, loading, reload } = useLoad(() => pluginRepo.listAll(), []);
  const plugins: PluginOutputDTO[] = data ?? [];
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const toggle = async (id: string, enabled: boolean) => {
    setBusy(id);
    setError(null);
    try {
      await pluginRepo.setEnabled(id, enabled);
    } catch (e) {
      setError(`No se pudo ${enabled ? "habilitar" : "deshabilitar"} el plugin: ${errorText(e)}`);
    } finally {
      setBusy(null);
      reload();
    }
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
      <header>
        <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Plugins</h1>
        <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
          Cada modelo de equipo tiene su propio plugin, que sabe interpretar sus mensajes. Con un plugin
          deshabilitado, los mensajes de ese modelo se guardan como recibidos pero no se interpretan.
        </p>
      </header>

      {loadError && <ErrorNotice message={`No se pudo cargar la lista de plugins: ${loadError}`} onRetry={reload} />}
      {error && <ErrorNotice message={error} onDismiss={() => setError(null)} />}

      {data === null ? (
        <div style={{ color: "var(--fg-muted)", fontSize: 12 }}>{loading ? "Cargando…" : "No hay datos para mostrar."}</div>
      ) : (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(auto-fill, minmax(280px, 1fr))", gap: 12 }}>
          {plugins.map((p) => (
            <PluginCard
              key={p.id}
              plugin={p}
              busy={busy === p.id}
              onToggle={(enabled) => toggle(p.id, enabled)}
            />
          ))}
        </div>
      )}
    </div>
  );
}

function PluginCard({
  plugin,
  busy,
  onToggle,
}: {
  plugin: PluginOutputDTO;
  busy: boolean;
  onToggle: (enabled: boolean) => void;
}) {
  const isBuiltin = plugin.source.kind === "builtin";
  return (
    <div
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
        opacity: plugin.enabled ? 1 : 0.65,
      }}
    >
      <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 8 }}>
        <strong style={{ fontSize: 13 }}>{plugin.displayName}</strong>
        <span
          style={{
            fontSize: 10,
            padding: "2px 6px",
            borderRadius: 4,
            background: isBuiltin ? "rgba(59,130,246,0.2)" : "rgba(16,185,129,0.2)",
            color: isBuiltin ? "var(--accent)" : "var(--green)",
            border: `1px solid ${isBuiltin ? "var(--accent)" : "var(--green)"}`,
          }}
        >
          {isBuiltin ? "incluido" : "agregado"}
        </span>
      </div>
      <div style={{ fontSize: 11, color: "var(--fg-muted)", marginBottom: 8 }}>
        {KIND_LABEL[plugin.kind] ?? plugin.kind} · v{plugin.version} · {plugin.vendor}
      </div>
      <div style={{ fontSize: 11, color: "var(--fg-muted)", marginBottom: 12 }}>
        Soporta: {plugin.supportedTypes.join(", ")}
      </div>
      <div
        style={{
          display: "flex",
          alignItems: "center",
          justifyContent: "space-between",
          paddingTop: 10,
          borderTop: "1px solid var(--border)",
        }}
      >
        <span
          style={{
            fontSize: 11,
            color: plugin.enabled ? "var(--green)" : "var(--fg-dim)",
          }}
        >
          {plugin.enabled ? "✓ activo" : "○ deshabilitado"}
        </span>
        <button
          onClick={() => onToggle(!plugin.enabled)}
          disabled={busy}
          style={{
            fontSize: 11,
            padding: "4px 10px",
            borderRadius: 6,
            border: "1px solid var(--border)",
            background: plugin.enabled ? "transparent" : "var(--accent)",
            color: plugin.enabled ? "var(--fg)" : "white",
            cursor: busy ? "wait" : "pointer",
            opacity: busy ? 0.6 : 1,
          }}
          type="button"
          role="switch"
          aria-checked={plugin.enabled}
          aria-label={`Plugin ${plugin.displayName} habilitado`}
        >
          {busy ? "..." : plugin.enabled ? "Deshabilitar" : "Habilitar"}
        </button>
      </div>
    </div>
  );
}
