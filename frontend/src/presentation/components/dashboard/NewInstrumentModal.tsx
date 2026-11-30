// Panel: la ventana que aparece cuando se detecta un equipo nuevo, para ponerle nombre y salida.
import { useState } from "react";
import { askFolder, config as configRepo } from "@/adapters/ui/services";
import { onAccent } from "@/design-tokens/colors";
import { errorText } from "@/adapters/ui/useLoad";
import { Dialog, ErrorNotice } from "@/presentation/components/common/Feedback";
import { type PendingInstrument } from "@/adapters/ui/dashboardFeed";

export function NewInstrumentModal({
  instrument,
  onClose,
}: {
  instrument: PendingInstrument;
  onClose: () => void;
}) {
  const [outputDir, setOutputDir] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const pick = async () => {
    const folder = askFolder("Carpeta de salida para " + instrument.analyzerType);
    if (folder) setOutputDir(folder);
  };

  const save = async () => {
    if (!outputDir) return;
    setSaving(true);
    setError(null);
    try {
      const cfg = await configRepo.load();
      const existing = cfg.instruments[instrument.analyzerType] ?? {
        enabled: true,
        alias: null,
        outputDir: null,
        recentDir: null,
        showKey: null,
        showUnit: null,
        selectedParameters: null,
        hotFolderDir: null,
        hotFolderFormat: null,
      };
      await configRepo.save({
        ...cfg,
        instruments: {
          ...cfg.instruments,
          [instrument.analyzerType]: { ...existing, outputDir },
        },
      });
      onClose();
    } catch (e) {
      // la ventana queda abierta, con la carpeta elegida, para poder reintentar
      setError(`No se pudo guardar la carpeta: ${errorText(e)}`);
    } finally {
      setSaving(false);
    }
  };

  return (
    <Dialog title="Equipo nuevo detectado" onClose={onClose}>
      <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
        <div>
          <p style={{ margin: 0, fontSize: 12, color: "var(--fg-muted)" }}>
            {instrument.analyzerType} · SN {instrument.serial}
            {instrument.ip ? ` · ${instrument.ip}` : ""}
          </p>
        </div>

        <p style={{ margin: 0, fontSize: 12, color: "var(--fg)" }}>
          Elegí la carpeta donde se van a guardar las muestras de este equipo.
          Si omitís, se usa la carpeta global de la configuración.
        </p>

        <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
          <div
            style={{
              flex: 1,
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              padding: "6px 10px",
              fontSize: 12,
              color: outputDir ? "var(--fg)" : "var(--fg-dim)",
              fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
          >
            {outputDir ?? "— ninguna carpeta elegida —"}
          </div>
          <button
            type="button"
            onClick={pick}
            style={{
              padding: "6px 14px",
              background: "var(--bg-elev-3)",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              color: "var(--fg)",
              fontSize: 12,
              cursor: "pointer",
            }}
          >
            Elegir…
          </button>
        </div>

        {error && <ErrorNotice message={error} />}

        <div style={{ display: "flex", justifyContent: "flex-end", gap: 8, marginTop: 4 }}>
          <button
            type="button"
            onClick={onClose}
            style={{
              padding: "7px 18px",
              background: "transparent",
              border: "1px solid var(--border)",
              borderRadius: "var(--radius-sm)",
              color: "var(--fg-muted)",
              fontSize: 12,
              cursor: "pointer",
            }}
          >
            Omitir por ahora
          </button>
          <button
            type="button"
            onClick={save}
            disabled={!outputDir || saving}
            style={{
              padding: "7px 18px",
              background: outputDir ? "var(--accent)" : "var(--bg-elev-3)",
              border: "1px solid " + (outputDir ? "var(--accent)" : "var(--border)"),
              borderRadius: "var(--radius-sm)",
              color: outputDir ? onAccent : "var(--fg-dim)",
              fontSize: 12,
              fontWeight: 500,
              cursor: outputDir ? "pointer" : "not-allowed",
            }}
          >
            {saving ? "Guardando…" : "Guardar carpeta"}
          </button>
        </div>
      </div>
    </Dialog>
  );
}
