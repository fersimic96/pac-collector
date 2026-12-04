// Pantalla de Configuración: por cada equipo, su alias, el formato y la carpeta de salida para el LIMS.
import { useEffect, useState } from "react";
import type { HotFolderFormat, InstrumentRouteDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { deliveryLine, waitingLine, type FolderDeliveryNotice, type NoticeLine } from "@/adapters/ui/waitingForFolder";
import { CommitInput, FolderInput } from "@/presentation/components/config/inputs";
import { inputStyle } from "@/presentation/components/common/FormControls";

export function EquipmentRoutePanel({
  instruments,
  routes,
  deliveries = {},
  notices = {},
  onChange,
  onPickFolder,
}: {
  instruments: InstrumentOutputDTO[];
  routes: Record<string, InstrumentRouteDTO>;
  // cómo terminó la última bajada de cada equipo, por número de serie
  deliveries?: Record<string, FolderDeliveryNotice>;
  // lo que contestó el backend la última vez que se guardó la salida de cada equipo:
  // por qué no la guardó, o qué conviene revisar de la carpeta
  notices?: Record<string, NoticeLine[]>;
  onChange: (serial: string, patch: Partial<InstrumentRouteDTO>) => void;
  onPickFolder: (serial: string, label: string) => void;
}) {
  
  const types = useInstrumentTypes();
  const sorted = [...instruments].sort((a, b) => a.serial.localeCompare(b.serial));
  const [selectedSerial, setSelectedSerial] = useState<string>(() => sorted[0]?.serial ?? "");

  
  
  
  useEffect(() => {
    if (sorted.length === 0) {
      setSelectedSerial("");
      return;
    }
    if (!sorted.find((i) => i.serial === selectedSerial)) {
      setSelectedSerial(sorted[0].serial);
    }
  }, [sorted, selectedSerial]);

  const isConfigured = (serial: string) => {
    const r = routes[serial];
    return !!(r && r.hotFolderFormat !== null && r.hotFolderDir && r.hotFolderDir.length > 0);
  };
  const configuredCount = sorted.filter((i) => isConfigured(i.serial)).length;
  const inst = sorted.find((i) => i.serial === selectedSerial);
  const route = inst
    ? routes[inst.serial] ?? { hotFolderFormat: null, hotFolderDir: null, alias: null }
    : null;
  const active = route?.hotFolderFormat != null;
  // las muestras de este equipo que esperan carpeta, y cómo terminó la última bajada
  const waiting = inst ? waitingLine(inst.waitingForFolder, isConfigured(inst.serial)) : null;
  const delivered = inst && deliveries[inst.serial] ? deliveryLine(deliveries[inst.serial]) : null;

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 12, fontSize: 12 }}>
      <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
        <label htmlFor="route-serial" style={{ color: "var(--fg-muted)", minWidth: 110 }}>Equipo:</label>
        <select
          id="route-serial"
          value={selectedSerial}
          onChange={(e) => setSelectedSerial(e.currentTarget.value)}
          style={{ ...inputStyle, flex: 1 }}
        >
          {sorted.map((i) => {
            const r = routes[i.serial];
            const tag = isConfigured(i.serial) ? "✓" : "·";
            const alias = r?.alias ? ` · ${r.alias}` : "";
            const waitingTag = i.waitingForFolder > 0 ? ` · ${i.waitingForFolder} esperando carpeta` : "";
            return (
              <option key={i.serial} value={i.serial}>
                {tag}  {i.serial} · {i.analyzerType}{alias}{waitingTag}
              </option>
            );
          })}
        </select>
        <span
          title={`${configuredCount} de ${sorted.length} con carpeta configurada`}
          style={{
            color: "var(--fg-muted)",
            fontSize: 11,
            background: "var(--bg-elev-3)",
            padding: "2px 8px",
            borderRadius: "var(--radius-sm)",
            border: "1px solid var(--border)",
            whiteSpace: "nowrap",
          }}
        >
          {configuredCount}/{sorted.length} configurados
        </span>
      </div>

      {inst && route ? (
        <div style={{ display: "flex", flexDirection: "column", gap: 8 }}>
          <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
            <label htmlFor="route-alias" style={{ color: "var(--fg-muted)", minWidth: 110 }}>Alias:</label>
            <CommitInput
              id="route-alias"
              key={inst.serial}
              type="text"
              placeholder={`p.ej. ${inst.analyzerType}-${inst.serial.slice(0, 4)}`}
              value={route.alias ?? ""}
              onCommit={(v) => onChange(inst.serial, { alias: v.trim() || null })}
              style={{ ...inputStyle, flex: 1 }}
            />
          </div>

          <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
            <label htmlFor="route-format" style={{ color: "var(--fg-muted)", minWidth: 110 }}>Formato:</label>
            <select
              id="route-format"
              value={route.hotFolderFormat ?? ""}
              onChange={(e) => {
                const v = e.currentTarget.value;
                onChange(inst.serial, {
                  hotFolderFormat: v === "" ? null : (v as HotFolderFormat),
                });
              }}
              style={{ ...inputStyle, flex: 1 }}
            >
              <option value="">— desactivado —</option>
              <option value="csv_all">CSV (todos los datos)</option>
              {/* el formato clásico es para ensayos de destilación: lo dice la descripción del tipo que da el backend */}
              {types[inst.analyzerType]?.visualization === "distillation" && (
                <option value="lims_ethernet">TXT LIMS clásico</option>
              )}
            </select>
          </div>

          <div style={{ display: "flex", alignItems: "center", gap: 12 }}>
            <label htmlFor="route-folder" style={{ color: "var(--fg-muted)", minWidth: 110 }}>Carpeta:</label>
            <span style={{ flex: 1 }}>
              {active ? (
                <FolderInput
                  key={inst.serial}
                  value={route.hotFolderDir ?? ""}
                  placeholder="ruta completa de la carpeta que lee el LIMS"
                  onChange={(v) => onChange(inst.serial, { hotFolderDir: v.trim() || null })}
                  onBrowse={() =>
                    onPickFolder(
                      inst.serial,
                      `Carpeta destino para ${route.alias ?? inst.serial} (${inst.analyzerType})`,
                    )
                  }
                />
              ) : (
                <span style={{ color: "var(--fg-dim)", fontSize: 11 }}>
                  Elegí un formato primero para habilitar la carpeta destino.
                </span>
              )}
            </span>
          </div>

          {(notices[inst.serial] ?? []).map((line) => (
            <Notice key={line.text} line={line} />
          ))}
          {waiting && <Notice line={waiting} />}
          {delivered && <Notice line={delivered} />}
        </div>
      ) : null}
    </div>
  );
}

// una línea de aviso debajo de la carpeta: verde si salió bien, ámbar si hay algo para
// revisar, roja si no se guardó
const NOTICE_COLOR: Record<NoticeLine["tone"], string> = {
  ok: "var(--green)",
  warn: "var(--amber)",
  error: "var(--red)",
};

function Notice({ line }: { line: NoticeLine }) {
  return (
    <div
      role={line.tone === "error" ? "alert" : "status"}
      style={{
        marginLeft: 122,
        fontSize: 11,
        color: NOTICE_COLOR[line.tone],
      }}
    >
      {line.text}
    </div>
  );
}
