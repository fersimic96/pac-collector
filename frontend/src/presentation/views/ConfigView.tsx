

import React, { createContext, useContext, useEffect, useId, useState } from "react";
import type {
  AppConfigDTO,
  HotFolderFormat,
  InstrumentRouteDTO,
  InstrumentSettingsDTO,
} from "@/domain/outputDTO/AppConfigOutputDTO";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import {
  askFolder,
  config as configRepo,
  events,
  instruments as instrumentRepo,
  plugins as pluginRepo,
  server,
} from "@/adapters/ui/services";
import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";
import { NetworkDiagnostics } from "@/presentation/components/network/NetworkDiagnostics";
import { errorText } from "@/adapters/ui/useLoad";
import { useViewState } from "@/adapters/ui/viewState";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";


export function ConfigView() {
  // lo editado y todavía no guardado vive fuera de la pantalla: al ir a otra pantalla y
  // volver, sigue ahí. Antes se perdía sin aviso.
  const [unsaved, setUnsaved] = useViewState<AppConfigDTO | null>("config.unsaved", null);
  const [config, setConfig] = useState<AppConfigDTO | null>(unsaved);
  const [dirty, setDirty] = useState(unsaved !== null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [plugins, setPlugins] = useState<PluginOutputDTO[]>([]);
  const [instruments, setInstruments] = useState<InstrumentOutputDTO[]>([]);
  const [ips, setIps] = useState<string[]>([]);
  const [saving, setSaving] = useState(false);
  const [savedAt, setSavedAt] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  const refreshInstruments = async () => {
    try {
      const list = await instrumentRepo.listAll();
      setInstruments(list);
    } catch (e) {
      
      setError(`No se pudo actualizar la lista de equipos: ${errorText(e)}`);
    }
  };

  // trae todo lo que la pantalla necesita. keepEdits = no pisar lo que se estaba editando.
  const loadAll = async (keepEdits: boolean) => {
    try {
      const [cfg, plg, lips, insts] = await Promise.all([
        configRepo.load(),
        pluginRepo.listAll(),
        server.listLocalIps(),
        instrumentRepo.listAll(),
      ]);
      setPlugins(plg);
      setIps(lips);
      setInstruments(insts);
      setLoadError(null);
      if (keepEdits) return;

      const instrumentsMap = { ...cfg.instruments };
      for (const p of plg) {
        const t = p.supportedTypes[0];
        if (!instrumentsMap[t]) {
          instrumentsMap[t] = {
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
        }
      }
      setConfig({
        ...cfg,
        instruments: instrumentsMap,
        instrumentRoutes: cfg.instrumentRoutes ?? {},
      });
      setDirty(false);
    } catch (e) {
      setLoadError(errorText(e));
    }
  };

  useEffect(() => {
    // si quedaron cambios sin guardar de una visita anterior, se conservan
    loadAll(unsaved !== null);

    const unsub = events.subscribe((e) => {
      if (e.type === "instrument_discovered") {
        refreshInstruments();
      }
    });
    return unsub;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // lo editado se guarda fuera de la pantalla mientras no esté guardado
  useEffect(() => {
    setUnsaved(dirty ? config : null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [config, dirty]);

  // aviso del navegador al cerrar o recargar la página con cambios sin guardar
  useEffect(() => {
    if (!dirty) return;
    const warn = (e: BeforeUnloadEvent) => {
      e.preventDefault();
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  const save = async () => {
    if (!config) return;
    setSaving(true);
    setError(null);
    try {
      await configRepo.save(config);
      setSavedAt(Date.now());
      setDirty(false);
    } catch (e) {
      // lo editado queda en pantalla para corregir y volver a guardar
      setError(`No se pudo guardar la configuración: ${errorText(e)}`);
    } finally {
      setSaving(false);
    }
  };

  const discard = () => {
    setSavedAt(null);
    setError(null);
    loadAll(false);
  };

  if (!config) {
    return loadError ? (
      <ErrorNotice message={`No se pudo cargar la configuración: ${loadError}`} onRetry={() => loadAll(false)} />
    ) : (
      <div style={{ color: "var(--fg-muted)", fontSize: 12 }}>Cargando…</div>
    );
  }

  const markDirty = () => {
    setSavedAt(null);
    setDirty(true);
  };

  const updateGeneral = (patch: Partial<AppConfigDTO["general"]>) => {
    setConfig({ ...config, general: { ...config.general, ...patch } });
    markDirty();
  };
  const updateOutputFormats = (patch: Partial<AppConfigDTO["outputFormats"]>) => {
    setConfig({ ...config, outputFormats: { ...config.outputFormats, ...patch } });
    markDirty();
  };
  const updateInstrument = (type: string, patch: Partial<InstrumentSettingsDTO>) => {
    setConfig({
      ...config,
      instruments: {
        ...config.instruments,
        [type]: { ...config.instruments[type], ...patch },
      },
    });
    markDirty();
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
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

      {loadError && (
        <ErrorNotice message={`No se pudieron actualizar los datos de la pantalla: ${loadError}`} onRetry={() => loadAll(true)} />
      )}
      {error && <ErrorNotice message={error} onDismiss={() => setError(null)} />}

      <Card title="General — Formato de archivos de salida">
        <Row label="Delimitador entre campos">
          <RowInput
            value={config.general.delimiter}
            onChange={(e) => updateGeneral({ delimiter: e.currentTarget.value })}
            maxLength={4}
            style={{ ...inputStyle, width: 80, fontFamily: "ui-monospace, monospace" }}
          />
          <Hint>De fábrica: <code>;</code> · Para tabulación escribí la palabra <code>TAB</code></Hint>
        </Row>
        <Row label="Fin de línea (EOL)">
          <RowSelect
            value={config.general.eol}
            onChange={(e) => updateGeneral({ eol: e.currentTarget.value })}
            style={{ ...inputStyle, width: 140 }}
          >
            <option value="<none>">{"<none>"}</option>
            <option value="CR">CR</option>
            <option value="LF">LF</option>
            <option value="CR-LF">CR-LF</option>
          </RowSelect>
        </Row>
        <Row label="Mostrar clave del campo (key)">
          <Switch
            checked={config.general.showKey}
            onChange={(v) => updateGeneral({ showKey: v })}
            hint="Si está OFF, el output solo contiene valores"
          />
        </Row>
        <Row label="Mostrar unidad de medida">
          <Switch
            checked={config.general.showUnit}
            onChange={(v) => updateGeneral({ showUnit: v })}
            hint="Agrega 'unit' entre key y value"
          />
        </Row>
      </Card>

      <Card title="Naming de archivos">
        <Row label="Incluir N° de serie del analizador">
          <Switch
            checked={config.general.showAnalyzerSn}
            onChange={(v) => updateGeneral({ showAnalyzerSn: v })}
          />
        </Row>
        <Row label="Incluir SampleID">
          <Switch
            checked={config.general.showSampleId}
            onChange={(v) => updateGeneral({ showSampleId: v })}
          />
        </Row>
        <Row label="Incluir hora de inicio">
          <Switch
            checked={config.general.showStartTime}
            onChange={(v) => updateGeneral({ showStartTime: v })}
          />
        </Row>
        <Row label="">
          <span style={{ fontSize: 11, color: "var(--fg-muted)" }}>
            Ejemplo: <code style={{ color: "var(--fg)" }}>2125_29_20260425_1445.txt</code>
          </span>
        </Row>
      </Card>

      <Card title="Formatos de salida — qué archivos generar por cada muestra">
        <Row label="JSON crudo (auditoría)">
          <Switch
            checked={config.outputFormats.writeJson}
            onChange={(v) => updateOutputFormats({ writeJson: v })}
            hint="Backup byte-a-byte del equipo. Re-procesable. Recomendado dejar ON."
          />
        </Row>
        <Row label="TXT formato LIMS clásico (key;value;)">
          <Switch
            checked={config.outputFormats.writeLimsTxt}
            onChange={(v) => updateOutputFormats({ writeLimsTxt: v })}
            hint="Formato clásico Key;Value para sistemas LIMS"
          />
        </Row>
        <Row label="TXT legible (humano)">
          <Switch
            checked={config.outputFormats.writeLegibleTxt}
            onChange={(v) => updateOutputFormats({ writeLegibleTxt: v })}
            hint="Reporte agrupado en español con descripciones"
          />
        </Row>
        <Row label="CSV curva de destilación">
          <Switch
            checked={config.outputFormats.writeCurveCsv}
            onChange={(v) => updateOutputFormats({ writeCurveCsv: v })}
            hint="2 columnas (% recuperado, °C). Solo se genera si la muestra tiene curva."
          />
        </Row>
        <Row label="master.csv por equipo (1 fila/muestra)">
          <Switch
            checked={config.outputFormats.writeMasterCsv}
            onChange={(v) => updateOutputFormats({ writeMasterCsv: v })}
          />
        </Row>
        <Row label="master.csv global (consolidado)">
          <Switch
            checked={config.outputFormats.writeGlobalMasterCsv}
            onChange={(v) => updateOutputFormats({ writeGlobalMasterCsv: v })}
            hint="Un solo master.csv con las muestras de todos los equipos"
          />
        </Row>
        <Row label="Espejar a carpeta Recientes">
          <Switch
            checked={config.outputFormats.mirrorToRecent}
            onChange={(v) => updateOutputFormats({ mirrorToRecent: v })}
            hint="Además del archivo histórico, copia los archivos a la carpeta de recientes"
          />
        </Row>
      </Card>

      <Card title="Carpetas de almacenamiento">
        <p style={{ margin: "0 0 8px", fontSize: 11, color: "var(--fg-muted)" }}>
          Las muestras quedan en la base de datos del programa. Los archivos históricos (json, informes,
          curvas, master.csv) se escriben en la subcarpeta <code>db</code> de la carpeta de datos del
          programa, y los recientes en la subcarpeta <code>recent</code>. La carpeta de datos se elige al
          instalar (variable <code>PAC_COLLECTOR_DATA_DIR</code>) y no se cambia desde esta pantalla.
        </p>
        <Row label="Mantener últimas N en Recientes">
          <RowInput
            type="number"
            min={1}
            max={1000}
            value={config.general.recentKeep}
            onChange={(e) =>
              updateGeneral({ recentKeep: Math.max(1, parseInt(e.currentTarget.value) || 50) })
            }
            style={{ ...inputStyle, width: 80 }}
          />
          <Hint>Por cada tipo de archivo, en la carpeta de recientes quedan solo los últimos N.</Hint>
        </Row>
        <Row label="Conservar el histórico (días)">
          <RowInput
            type="number"
            min={0}
            max={36500}
            value={config.general.historyKeepDays}
            onChange={(e) => updateGeneral({ historyKeepDays: Math.max(0, parseInt(e.currentTarget.value) || 0) })}
            style={{ ...inputStyle, width: 80 }}
          />
          <Hint>0 = conservar siempre. Con otro valor, se borran los archivos por muestra más viejos (nunca master.csv ni la base de datos).</Hint>
        </Row>
        <Row label="Partir master.csv">
          <RowSelect
            value={config.general.masterCsvRotation}
            onChange={(e) => updateGeneral({ masterCsvRotation: e.currentTarget.value === "yearly" ? "yearly" : "none" })}
            style={{ ...inputStyle, width: 200 }}
          >
            <option value="none">No: un solo archivo</option>
            <option value="yearly">Sí: un archivo por año</option>
          </RowSelect>
          <Hint>Por año, el archivo pasa a llamarse master-2026.csv. No activar si el LIMS lee siempre master.csv.</Hint>
        </Row>
        <Row label="Copias de mensajes no reconocidos">
          <RowInput
            type="number"
            min={0}
            max={100000}
            value={config.general.unknownKeep}
            onChange={(e) => updateGeneral({ unknownKeep: Math.max(0, parseInt(e.currentTarget.value) || 0) })}
            style={{ ...inputStyle, width: 80 }}
          />
          <Hint>Cuántas copias en archivo quedan por grupo. 0 = sin límite. El mensaje original está siempre en la base.</Hint>
        </Row>
      </Card>

      <Card title="Servidor de red">
        <Row label="IP del servidor (la que se anuncia a los equipos)">
          <RowInput
            list="server-ip-options"
            value={config.general.selectedIp ?? ""}
            placeholder="(automático)"
            onChange={(e) => updateGeneral({ selectedIp: e.currentTarget.value.trim() || null })}
            style={{ ...inputStyle, width: 240, fontFamily: "ui-monospace, monospace" }}
          />
          <datalist id="server-ip-options">
            {ips.map((ip) => (
              <option key={ip} value={ip} />
            ))}
          </datalist>
          <Hint>
            Vacío = automático: a cada equipo se le anuncia la dirección de esta máquina por la que se llega a él.
            Se puede elegir una de la lista o escribirla. En Docker hay que escribir la dirección de la PC en la
            red del laboratorio, que no figura en la lista.
          </Hint>
        </Row>
        <Row label="Equipo en línea si avisó hace menos de (segundos)">
          <RowInput
            type="number"
            min={5}
            max={86400}
            value={config.general.onlineThresholdSeconds}
            onChange={(e) => updateGeneral({ onlineThresholdSeconds: Math.max(5, parseInt(e.currentTarget.value) || 60) })}
            style={{ ...inputStyle, width: 80 }}
          />
        </Row>
        <Row label="Auto-start del servidor al abrir">
          <Switch
            checked={config.general.autoStartServer}
            onChange={(v) => updateGeneral({ autoStartServer: v })}
          />
        </Row>
        <Row label="Consultar a los equipos">
          <Switch
            checked={config.general.pollEnabled}
            onChange={(v) => updateGeneral({ pollEnabled: v })}
          />
          <Hint>
            Encendido: el programa llama a los equipos cargados como "Consulta" (OptiDist), y vuelve a hacerlo
            solo cada vez que se abre. Apagado: no los consulta. Es lo mismo que el botón Iniciar / Detener
            consulta de la pantalla Equipos. Que se lean o no los resultados se elige en cada equipo.
          </Hint>
        </Row>
      </Card>

      <Card title="Print Server (modo Iris)">
        <Row label="Habilitar print server">
          <Switch
            checked={config.general.printServerEnabled}
            onChange={(v) => updateGeneral({ printServerEnabled: v })}
          />
          <Hint>
            Activar para equipos en modo Iris/Print (e.g. OptiFZP). El equipo apunta su Printer IP
            al server. Por defecto desactivado para no chocar con CUPS en macOS dev.
          </Hint>
        </Row>
        <Row label="Puerto IPP">
          <RowInput
            type="number"
            min={1}
            max={65535}
            value={config.general.printPort}
            onChange={(e) =>
              updateGeneral({
                printPort: Math.max(1, Math.min(65535, parseInt(e.currentTarget.value) || 631)),
              })
            }
            style={{ ...inputStyle, width: 100 }}
          />
          <Hint>Default 631 (IPP). Algunos equipos usan 9100 (JetDirect raw).</Hint>
        </Row>
      </Card>

      <Card title="Diagnóstico de red">
        <NetworkDiagnostics />
      </Card>

      <Card title="Salidas para automatización (hot folders)">
        <p style={{ margin: "0 0 12px", fontSize: 11, color: "var(--fg-muted)" }}>
          Lista dinámica de equipos detectados. Cuando un equipo nuevo conecta, aparece
          automáticamente. Por cada equipo elegí formato de salida y carpeta destino —
          cuando llegue una muestra, el archivo se escribe ahí para que una automatización
          (script, tarea programada, LIMS) lo consuma. El histórico completo en DB siempre
          se guarda aparte, independientemente de esta configuración.
        </p>
        {instruments.length === 0 ? (
          <div style={{ color: "var(--fg-dim)", fontSize: 12, padding: "12px 0" }}>
            Ningún equipo detectado todavía. Cuando un equipo PAC mande su
            primer mensaje, aparece acá automáticamente para que le
            asignes carpeta destino.
          </div>
        ) : (
          <EquipmentRoutePanel
            instruments={instruments}
            routes={config.instrumentRoutes ?? {}}
            onChange={async (serial, patch) => {
              const prev = (config.instrumentRoutes ?? {})[serial] ?? {
                hotFolderFormat: null,
                hotFolderDir: null,
                alias: null,
              };
              const next: InstrumentRouteDTO = { ...prev, ...patch };
              
              
              setConfig((c) =>
                c
                  ? {
                      ...c,
                      instrumentRoutes: { ...c.instrumentRoutes, [serial]: next },
                    }
                  : c,
              );
              try {
                await instrumentRepo.setRoute(serial, {
                  hotFolderFormat: next.hotFolderFormat,
                  hotFolderDir: next.hotFolderDir,
                  alias: next.alias,
});
              } catch (e) {
                setError(`No se pudo guardar la salida del equipo: ${errorText(e)}`);
              }
            }}
            onPickFolder={async (serial, label) => {
              const folder = askFolder(label);
              if (folder) {
                
                const prev = (config.instrumentRoutes ?? {})[serial] ?? {
                  hotFolderFormat: null,
                  hotFolderDir: null,
                  alias: null,
                };
                const next: InstrumentRouteDTO = { ...prev, hotFolderDir: folder };
                setConfig((c) =>
                  c
                    ? {
                        ...c,
                        instrumentRoutes: { ...c.instrumentRoutes, [serial]: next },
                      }
                    : c,
                );
                try {
                  await instrumentRepo.setRoute(serial, {
                    hotFolderFormat: next.hotFolderFormat,
                    hotFolderDir: next.hotFolderDir,
                    alias: next.alias,
});
                } catch (e) {
                  setError(`No se pudo guardar la salida del equipo: ${errorText(e)}`);
                }
              }
            }}
          />
        )}
      </Card>

      <Card title="Equipos — Configuración por modelo">
        {plugins.map((p) => {
          const type = p.supportedTypes[0];
          const inst = config.instruments[type];
          if (!inst) return null;
          return (
            <details
              key={type}
              style={{
                background: "var(--bg-elev-3)",
                border: "1px solid var(--border)",
                borderRadius: "var(--radius-sm)",
                padding: "10px 12px",
                marginBottom: 8,
              }}
            >
              <summary style={{ cursor: "pointer", display: "flex", alignItems: "center", gap: 10 }}>
                <strong style={{ fontSize: 13 }}>{p.displayName}</strong>
                <span style={{ fontSize: 11, color: "var(--fg-muted)" }}>{type}</span>
              </summary>
              <div style={{ marginTop: 12, display: "flex", flexDirection: "column", gap: 8 }}>
                <p style={{ margin: 0, fontSize: 11, color: "var(--fg-muted)" }}>
                  Las carpetas destino se configuran arriba en{" "}
                  <strong>“Salidas para automatización (hot folders)”</strong>{" "}
                por equipo y serial. Acá quedan sólo overrides de formato. Para dejar de procesar un
                  modelo, deshabilitá su plugin en <strong>Plugins</strong>; para un equipo puntual,
                  en <strong>Equipos</strong>.
                </p>
                <Row label="Override ShowKey (override del global)">
                  <RowSelect
                    value={inst.showKey === null ? "" : inst.showKey ? "true" : "false"}
                    onChange={(e) => {
                      const v = e.currentTarget.value;
                      updateInstrument(type, {
                        showKey: v === "" ? null : v === "true",
                      });
                    }}
                    style={{ ...inputStyle, width: 140 }}
                  >
                    <option value="">(usar global: {String(config.general.showKey)})</option>
                    <option value="true">true</option>
                    <option value="false">false</option>
                  </RowSelect>
                </Row>
                <Row label="Override ShowUnit">
                  <RowSelect
                    value={inst.showUnit === null ? "" : inst.showUnit ? "true" : "false"}
                    onChange={(e) => {
                      const v = e.currentTarget.value;
                      updateInstrument(type, {
                        showUnit: v === "" ? null : v === "true",
                      });
                    }}
                    style={{ ...inputStyle, width: 140 }}
                  >
                    <option value="">(usar global: {String(config.general.showUnit)})</option>
                    <option value="true">true</option>
                    <option value="false">false</option>
                  </RowSelect>
                </Row>
              </div>
            </details>
          );
        })}
      </Card>
    </div>
  );
}

function EquipmentRoutePanel({
  instruments,
  routes,
  onChange,
  onPickFolder,
}: {
  instruments: InstrumentOutputDTO[];
  routes: Record<string, InstrumentRouteDTO>;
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
            return (
              <option key={i.serial} value={i.serial}>
                {tag}  {i.serial} · {i.analyzerType}{alias}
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
        </div>
      ) : null}
    </div>
  );
}

function Card({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        padding: 16,
      }}
    >
      <h3 style={{ margin: "0 0 12px", fontSize: 13, fontWeight: 500 }}>{title}</h3>
      <div style={{ display: "flex", flexDirection: "column", gap: 8 }}>{children}</div>
    </section>
  );
}

// el id del campo de la fila, para que la etiqueta quede asociada a su campo
const RowIdContext = createContext<string | undefined>(undefined);

function Row({ label, children }: { label: string; children: React.ReactNode }) {
  const id = useId();
  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "260px 1fr",
        gap: 12,
        alignItems: "center",
        fontSize: 12,
      }}
    >
      {label ? (
        <label htmlFor={id} style={{ color: "var(--fg-muted)" }}>
          {label}
        </label>
      ) : (
        <span />
      )}
      <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
        <RowIdContext.Provider value={id}>{children}</RowIdContext.Provider>
      </div>
    </div>
  );
}

// campo de texto y lista que toman el id de la fila donde están
function RowInput(props: React.InputHTMLAttributes<HTMLInputElement>) {
  return <input id={useContext(RowIdContext)} {...props} />;
}

function RowSelect(props: React.SelectHTMLAttributes<HTMLSelectElement>) {
  return <select id={useContext(RowIdContext)} {...props} />;
}

// interruptor: un botón de verdad, que se maneja con teclado y dice su estado
function Switch({
  checked,
  onChange,
  hint,
}: {
  checked: boolean;
  onChange: (v: boolean) => void;
  hint?: string;
}) {
  const id = useContext(RowIdContext);
  return (
    <span style={{ display: "flex", alignItems: "center", gap: 8 }}>
      <button
        type="button"
        role="switch"
        id={id}
        aria-checked={checked}
        onClick={() => onChange(!checked)}
        style={{
          width: 32,
          height: 18,
          borderRadius: 18,
          background: checked ? "var(--accent)" : "var(--bg-elev-3)",
          border: "1px solid var(--border-strong)",
          position: "relative",
          transition: "background 100ms ease",
          padding: 0,
          flexShrink: 0,
        }}
      >
        <span
          style={{
            position: "absolute",
            top: 1,
            left: checked ? 14 : 1,
            width: 14,
            height: 14,
            borderRadius: "50%",
            background: "white",
            transition: "left 100ms ease",
          }}
        />
      </button>
      <span aria-hidden="true" style={{ fontSize: 11, color: "var(--fg)" }}>{checked ? "ON" : "OFF"}</span>
      {hint && <span style={{ fontSize: 11, color: "var(--fg-dim)" }}>{hint}</span>}
    </span>
  );
}

// Campo de texto que avisa el cambio recién al salir del campo o al tocar Enter.
// Para los datos que se guardan solos: antes salía un pedido de guardado por cada tecla.
function CommitInput({
  value,
  onCommit,
  ...rest
}: { value: string; onCommit: (v: string) => void } & Omit<React.InputHTMLAttributes<HTMLInputElement>, "value" | "onChange">) {
  const [text, setText] = useState(value);
  useEffect(() => setText(value), [value]);
  const commit = () => {
    if (text !== value) onCommit(text);
  };
  return (
    <input
      {...rest}
      value={text}
      onChange={(e) => setText(e.currentTarget.value)}
      onBlur={commit}
      onKeyDown={(e) => {
        if (e.key === "Enter") commit();
      }}
    />
  );
}

function FolderInput({
  value,
  placeholder,
  onChange,
  onBrowse,
}: {
  value: string;
  placeholder: string;
  onChange: (v: string) => void;
  onBrowse: () => void;
}) {
  return (
    <span style={{ display: "flex", gap: 6, flex: 1, alignItems: "center" }}>
      <CommitInput
        id="route-folder"
        value={value}
        placeholder={placeholder}
        onCommit={onChange}
        style={{ ...inputStyle, flex: 1, fontFamily: "ui-monospace, monospace" }}
      />
      <button
        type="button"
        onClick={onBrowse}
        style={{
          background: "var(--bg-elev-3)",
          border: "1px solid var(--border)",
          borderRadius: "var(--radius-sm)",
          padding: "6px 10px",
          color: "var(--fg)",
          fontSize: 11,
          cursor: "pointer",
        }}
      >
        Escribir ruta…
      </button>
    </span>
  );
}

function Hint({ children }: { children: React.ReactNode }) {
  return (
    <span style={{ fontSize: 11, color: "var(--fg-dim)" }}>{children}</span>
  );
}

const inputStyle: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "6px 10px",
  color: "var(--fg)",
  fontSize: 12,
};
