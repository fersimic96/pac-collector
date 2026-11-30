

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { events, samples as repo } from "@/adapters/ui/services";
import { errorText, isAbort } from "@/adapters/ui/useLoad";
import { toggleSelection, type ColorSelection } from "@/adapters/ui/selectionColors";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { Correction } from "@/domain/entities/Correction";
import { chartPalette } from "@/design-tokens/colors";
import type { Visualization } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { CompositionStub } from "@/presentation/components/analysis/CompositionStub";
import { DistillationOverlay } from "@/presentation/components/analysis/DistillationOverlay";
import { DualAxisStub } from "@/presentation/components/analysis/DualAxisStub";
import { Empty } from "@/presentation/components/analysis/Empty";
import { type Picked } from "@/presentation/components/analysis/types";
import { SamplesGroup } from "@/presentation/components/analysis/SamplesGroup";
import { ScalarTrend } from "@/presentation/components/analysis/ScalarTrend";

const COLORS = chartPalette;

// cuántas muestras se piden por vez
const PAGE_SIZE = 200;

type VizType = "distillation-overlay" | "scalar-trend" | "dual-axis" | "composition" | "unknown";

// cómo se dibuja cada forma de mostrar que declara el backend para un tipo de equipo
const VIZ_BY_VISUALIZATION: Record<Visualization, VizType> = {
  distillation: "distillation-overlay",
  scalar: "scalar-trend",
  dual: "dual-axis",
  composition: "composition",
  none: "unknown",
};

export function AnalysisView() {
  const types = useInstrumentTypes();
  const [samples, setSamples] = useState<SampleOutputDTO[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  // muestra → color. De acá salen el color de la lista Y el del gráfico.
  const [selection, setSelection] = useState<ColorSelection>(new Map());
  // las muestras elegidas se guardan enteras: siguen dibujadas aunque la lista se recargue
  const [pickedSamples, setPickedSamples] = useState<Record<string, SampleOutputDTO>>({});
  const request = useRef<AbortController | null>(null);

  // pide muestras desde "from". Con from = 0 reemplaza la lista; si no, agrega al final.
  const load = useCallback(async (from: number, count: number) => {
    request.current?.abort();
    const controller = new AbortController();
    request.current = controller;
    setLoading(true);
    try {
      const page = await repo.listPaginated({}, from, count, controller.signal);
      if (controller.signal.aborted) return;
      // se compara lo que se informa: los valores corregidos, en las muestras que los tienen
      const items = page.items.map((s) => Correction.reported(s));
      setSamples((prev) => {
        if (from === 0) return items;
        const known = new Set(prev.map((s) => s.uuid));
        return [...prev, ...items.filter((s) => !known.has(s.uuid))];
      });
      setTotal(page.total);
      setError(null);
    } catch (e) {
      if (controller.signal.aborted || isAbort(e)) return;
      setError(errorText(e));
    } finally {
      if (request.current === controller) setLoading(false);
    }
  }, []);

  useEffect(() => {
    load(0, PAGE_SIZE);
    return () => request.current?.abort();
  }, [load]);

  // al llegar una muestra nueva se vuelve a pedir lo que ya estaba cargado
  const loadedCount = useRef(PAGE_SIZE);
  loadedCount.current = Math.max(PAGE_SIZE, samples.length);
  useEffect(() => {
    return events.subscribe((e) => {
      if (e.type === "sample_received") load(0, loadedCount.current);
    });
  }, [load]);

  const grouped = useMemo(() => {
    const m: Record<string, SampleOutputDTO[]> = {};
    for (const s of samples) {
      (m[s.analyzerType] ??= []).push(s);
    }
    return m;
  }, [samples]);

  const picked: Picked[] = useMemo(
    () =>
      [...selection.entries()]
        .map(([uuid, color]) => ({ sample: pickedSamples[uuid], color }))
        .filter((x): x is Picked => x.sample !== undefined),
    [selection, pickedSamples],
  );

  const lockedAnalyzerType = picked[0]?.sample.analyzerType ?? null;

  const vizType: VizType = useMemo(() => {
    if (!lockedAnalyzerType) return "unknown";
    const type = types[lockedAnalyzerType];
    return type ? VIZ_BY_VISUALIZATION[type.visualization] : "unknown";
  }, [lockedAnalyzerType, types]);

  const full = selection.size >= COLORS.length;

  const toggle = (sample: SampleOutputDTO) => {
    // solo se comparan muestras del mismo tipo de equipo
    if (!selection.has(sample.uuid) && lockedAnalyzerType && sample.analyzerType !== lockedAnalyzerType) return;
    setPickedSamples((prev) => ({ ...prev, [sample.uuid]: sample }));
    setSelection((prev) => toggleSelection(prev, sample.uuid, COLORS));
  };
  const clearSelection = () => {
    setSelection(new Map());
    setPickedSamples({});
  };

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16, height: "100%" }}>
      <header>
        <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Análisis</h1>
        <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
          Compará hasta {COLORS.length} muestras del mismo tipo de equipo. La visualización se elige
          automáticamente según el tipo (curvas, tendencias, composición).
        </p>
      </header>

      {error && (
        <ErrorNotice
          message={`No se pudieron cargar las muestras: ${error}`}
          onRetry={() => load(0, loadedCount.current)}
        />
      )}

      <div style={{ display: "grid", gridTemplateColumns: "300px 1fr", gap: 16, flex: 1, minHeight: 0 }}>
        <aside
          aria-label="Muestras para comparar"
          style={{
            background: "var(--bg-elev-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--radius)",
            padding: 12,
            overflow: "auto",
            display: "flex",
            flexDirection: "column",
            gap: 12,
          }}
        >
          <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center" }}>
            <span style={{ fontSize: 11, color: "var(--fg-muted)" }} aria-live="polite">
              {selection.size} seleccionada{selection.size === 1 ? "" : "s"}
              {lockedAnalyzerType ? ` · ${lockedAnalyzerType}` : ""}
              {full ? " · máximo alcanzado" : ""}
            </span>
            {selection.size > 0 && (
              <button
                type="button"
                onClick={clearSelection}
                style={{
                  background: "var(--bg-elev-3)",
                  border: "1px solid var(--border)",
                  borderRadius: 4,
                  padding: "2px 8px",
                  color: "var(--fg-muted)",
                  fontSize: 11,
                }}
              >
                limpiar
              </button>
            )}
          </div>

          {samples.length === 0 ? (
            <div style={{ color: "var(--fg-dim)", fontSize: 12, padding: 8 }}>
              {loading ? "Cargando…" : error ? "No hay datos para mostrar." : "Sin muestras todavía."}
            </div>
          ) : (
            Object.entries(grouped).map(([type, list]) => (
              <SamplesGroup
                key={type}
                type={type}
                samples={list}
                selection={selection}
                lockedType={lockedAnalyzerType}
                full={full}
                onToggle={toggle}
              />
            ))
          )}

          {samples.length > 0 && (
            <div style={{ fontSize: 11, color: "var(--fg-muted)", display: "flex", flexDirection: "column", gap: 6 }}>
              <span>
                Se muestran las {samples.length} más recientes de {total}.
              </span>
              {samples.length < total && (
                <button
                  type="button"
                  disabled={loading}
                  onClick={() => load(samples.length, PAGE_SIZE)}
                  style={{
                    background: "var(--bg-elev-3)",
                    border: "1px solid var(--border)",
                    borderRadius: 4,
                    padding: "4px 8px",
                    color: "var(--fg)",
                    fontSize: 11,
                  }}
                >
                  {loading ? "Cargando…" : `Cargar ${Math.min(PAGE_SIZE, total - samples.length)} más`}
                </button>
              )}
            </div>
          )}
        </aside>

        <main
          style={{
            background: "var(--bg-elev-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--radius)",
            padding: 16,
            overflow: "auto",
          }}
        >
          {picked.length === 0 ? (
            <Empty
              text="Seleccioná muestras de la barra izquierda"
              hint="La visualización se adapta al tipo del equipo (curva, tendencia, etc.)"
            />
          ) : vizType === "distillation-overlay" ? (
            <DistillationOverlay picked={picked} />
          ) : vizType === "scalar-trend" ? (
            <ScalarTrend picked={picked} type={types[picked[0].sample.analyzerType]} />
          ) : vizType === "dual-axis" ? (
            <DualAxisStub samples={picked.map((x) => x.sample)} />
          ) : vizType === "composition" ? (
            <CompositionStub samples={picked.map((x) => x.sample)} type={types[picked[0].sample.analyzerType]} />
          ) : (
            <Empty text={`No hay un plugin que diga cómo mostrar el tipo ${picked[0].sample.analyzerType}`} />
          )}
        </main>
      </div>
    </div>
  );
}
