// Pantalla de Configuración: el título, el aviso de "cambios sin guardar" y los botones Descartar y Guardar.

export function ConfigHeader({
  dirty,
  saving,
  savedAt,
  save,
  discard,
}: {
  dirty: boolean;
  saving: boolean;
  savedAt: number | null;
  save: () => void;
  discard: () => void;
}) {
  return (
    <header style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between" }}>
      <div>
        <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Configuración</h1>
        <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
          Los cambios se aplican recién al tocar <strong>Guardar configuración</strong>. La excepción
          son las salidas por equipo (alias, formato y carpeta), que se guardan solas.
        </p>
      </div>
      <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
        <span role="status" style={{ fontSize: 11, color: dirty ? "var(--amber)" : "var(--green)" }}>
          {dirty ? "Cambios sin guardar" : savedAt ? "✓ Guardado" : ""}
        </span>
        {dirty && (
          <button
            type="button"
            onClick={discard}
            disabled={saving}
            style={{
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              padding: "8px 12px",
              color: "var(--fg)",
              fontSize: 12,
            }}
          >
            Descartar
          </button>
        )}
        <button
          type="button"
          onClick={save}
          disabled={saving || !dirty}
          style={{
            background: "var(--accent)",
            border: "none",
            borderRadius: "var(--radius-sm)",
            padding: "8px 16px",
            color: "white",
            fontSize: 12,
            fontWeight: 500,
            cursor: saving ? "wait" : undefined,
          }}
        >
          {saving ? "Guardando..." : "Guardar configuración"}
        </button>
      </div>
    </header>
  );
}
