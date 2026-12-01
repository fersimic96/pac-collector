

import { useEffect, useState } from "react";
import type { AppConfigDTO, InstrumentRouteDTO, InstrumentSettingsDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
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
import { Card } from "@/presentation/components/common/FormControls";
import { ConfigHeader } from "@/presentation/components/config/ConfigHeader";
import { FileFormatCard, FileNamingCard } from "@/presentation/components/config/FileCards";
import { HotFolderCard } from "@/presentation/components/config/HotFolderCard";
import { ModelOverridesCard } from "@/presentation/components/config/ModelOverridesCard";
import { OutputFormatsCard } from "@/presentation/components/config/OutputFormatsCard";
import { PrintServerCard, ServerCard } from "@/presentation/components/config/NetworkCards";
import { StorageCard } from "@/presentation/components/config/StorageCard";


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

  // cambia la salida de un equipo. Se guarda sola, sin pasar por "Guardar configuración".
  const changeRoute = async (serial: string, patch: Partial<InstrumentRouteDTO>) => {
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
  };

  // elegir la carpeta de salida de un equipo
  const pickFolder = async (serial: string, label: string) => {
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
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
      <ConfigHeader dirty={dirty} saving={saving} savedAt={savedAt} save={save} discard={discard} />

      {loadError && (
        <ErrorNotice message={`No se pudieron actualizar los datos de la pantalla: ${loadError}`} onRetry={() => loadAll(true)} />
      )}
      {error && <ErrorNotice message={error} onDismiss={() => setError(null)} />}

      <FileFormatCard config={config} updateGeneral={updateGeneral} />
      <FileNamingCard config={config} updateGeneral={updateGeneral} />
      <OutputFormatsCard config={config} updateOutputFormats={updateOutputFormats} />
      <StorageCard config={config} updateGeneral={updateGeneral} />
      <ServerCard config={config} ips={ips} updateGeneral={updateGeneral} />
      <PrintServerCard config={config} updateGeneral={updateGeneral} />

      <Card title="Diagnóstico de red">
        <NetworkDiagnostics />
      </Card>

      <HotFolderCard instruments={instruments} config={config} onChange={changeRoute} onPickFolder={pickFolder} />
      <ModelOverridesCard plugins={plugins} config={config} updateInstrument={updateInstrument} />
    </div>
  );
}
