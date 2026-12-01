

import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { events, samples as repo } from "@/adapters/ui/services";
import { errorText, isAbort } from "@/adapters/ui/useLoad";
import { useSortedRows } from "@/adapters/ui/sorting";
import { toggleSelection, type ColorSelection } from "@/adapters/ui/selectionColors";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { chartBackground, chartPalette } from "@/design-tokens/colors";
import type { InstrumentTypeOutputDTO, Visualization } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { primaryValue } from "@/domain/entities/SampleResult";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { ErrorNotice, SortHeader } from "@/presentation/components/common/Feedback";
import { formatDate, formatDateTime } from "@/adapters/ui/dates";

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

// una muestra elegida, con el color que le tocó
interface Picked {
  sample: SampleOutputDTO;
  color: string;
}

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
      setSamples((prev) => {
        if (from === 0) return page.items;
        const known = new Set(prev.map((s) => s.uuid));
        return [...prev, ...page.items.filter((s) => !known.has(s.uuid))];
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

function SamplesGroup({
  type,
  samples,
  selection,
  lockedType,
  full,
  onToggle,
}: {
  type: string;
  samples: SampleOutputDTO[];
  selection: ColorSelection;
  lockedType: string | null;
  full: boolean;
  onToggle: (sample: SampleOutputDTO) => void;
}) {
  const otherType = lockedType !== null && lockedType !== type;
  return (
    <div>
      <div
        style={{
          fontSize: 11,
          color: "var(--fg-muted)",
          textTransform: "uppercase",
          letterSpacing: 0.5,
          marginBottom: 6,
          opacity: otherType ? 0.6 : 1,
        }}
      >
        {type} · {samples.length}
      </div>
      <ul style={{ listStyle: "none", padding: 0, margin: 0, display: "flex", flexDirection: "column", gap: 4 }}>
        {samples.map((s) => {
          const color = selection.get(s.uuid) ?? null;
          const isSelected = color !== null;
          // no se puede elegir: es de otro tipo, o ya se llegó al máximo
          const disabled = !isSelected && (otherType || full);
          return (
            <li key={s.uuid}>
              <button
                type="button"
                className="pac-row-button"
                aria-pressed={isSelected}
                disabled={disabled}
                title={
                  disabled
                    ? otherType
                      ? `Solo se comparan muestras del mismo tipo (${lockedType})`
                      : "Ya se eligió el máximo de muestras"
                    : undefined
                }
                onClick={() => onToggle(s)}
                style={{
                  padding: "6px 8px",
                  background: isSelected ? "var(--bg-elev-3)" : "transparent",
                  borderLeft: `3px solid ${color ?? "transparent"}`,
                  borderRadius: 4,
                  fontSize: 12,
                  fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
                }}
              >
                <div style={{ color: "var(--fg)" }}>{s.sampleIdentifier}</div>
                <div style={{ fontSize: 10, color: "var(--fg-muted)" }}>
                  {s.serial} · {formatDate(s.startAt ?? s.receivedAt)}
                </div>
              </button>
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function DistillationOverlay({ picked }: { picked: Picked[] }) {
  const W = 720, H = 420, padL = 50, padR = 20, padT = 16, padB = 32;

  // el color de cada curva es el mismo que tiene la muestra en la lista
  const lines = picked.map((x) => ({
    sample: x.sample,
    color: x.color,
    points: buildCurvePoints(x.sample),
  }));

  const allTemps = lines.flatMap((l) => l.points.map((p) => p.temperatureC));
  const minY = Math.min(...allTemps, 0);
  const maxY = Math.max(...allTemps, 100);
  const yRange = maxY - minY || 1;
  const sx = (pct: number) => padL + (pct / 100) * (W - padL - padR);
  const sy = (t: number) => H - padB - ((t - minY) / yRange) * (H - padT - padB);

  return (
    <div>
      <h3 style={{ margin: "0 0 12px", fontSize: 13 }}>
        Curvas de destilación · {picked.length} muestra{picked.length === 1 ? "" : "s"}
      </h3>
      <svg
        width={W}
        height={H}
        style={{ background: chartBackground, borderRadius: 6 }}
        role="img"
        aria-label={`Curvas de destilación de ${picked.length} muestras. Los valores están en la lista de abajo.`}
      >
        {[0, 25, 50, 75, 100].map((p) => (
          <line key={`vx-${p}`} x1={sx(p)} y1={padT} x2={sx(p)} y2={H - padB} stroke="var(--border)" strokeWidth="0.5" />
        ))}
        {[0, 0.25, 0.5, 0.75, 1].map((f) => {
          const t = minY + f * yRange;
          return (
            <g key={`hy-${f}`}>
              <line x1={padL} y1={sy(t)} x2={W - padR} y2={sy(t)} stroke="var(--border)" strokeWidth="0.5" />
              <text x={padL - 6} y={sy(t) + 3} fontSize="9" fill="var(--fg-dim)" textAnchor="end">
                {t.toFixed(0)}°
              </text>
            </g>
          );
        })}
        {[0, 25, 50, 75, 100].map((p) => (
          <text key={`tx-${p}`} x={sx(p)} y={H - padB + 14} fontSize="9" fill="var(--fg-dim)" textAnchor="middle">
            {p}%
          </text>
        ))}
        {lines.map((l) => (
          <g key={l.sample.uuid}>
            <path
              d={l.points
                .map((p, i) => `${i === 0 ? "M" : "L"}${sx(p.pctRecovered).toFixed(1)},${sy(p.temperatureC).toFixed(1)}`)
                .join(" ")}
              fill="none"
              stroke={l.color}
              strokeWidth="1.5"
            />
          </g>
        ))}
      </svg>
      <Legend
        items={lines.map((l) => ({
          color: l.color,
          label: `${l.sample.sampleIdentifier} (${l.sample.serial})`,
          subtitle: `${l.points.length} puntos · IBP ${l.sample.ibp?.toFixed(1) ?? "—"}°C / FBP ${l.sample.fbp?.toFixed(1) ?? "—"}°C`,
        }))}
      />
    </div>
  );
}

function ScalarTrend({ picked, type }: { picked: Picked[]; type: InstrumentTypeOutputDTO | undefined }) {
  const samples = picked.map((x) => x.sample);
  // qué campo es el resultado, con qué etiqueta y en qué unidad, lo dice el backend
  if (!type || type.primaryKeys.length === 0) {
    return <Empty text={`El plugin de ${samples[0].analyzerType} no declara cuál es su resultado principal`} />;
  }
  const meta = { label: type.primaryLabel, unit: type.primaryUnit };

  const values = picked
    .map(({ sample: s, color }) => {
      const v = primaryValue(s, type)?.value ?? NaN;
      return { sample: s, color, x: new Date(s.startAt ?? s.receivedAt).getTime(), y: v };
    })
    .filter((p) => Number.isFinite(p.y))
    .sort((a, b) => a.x - b.x);

  if (values.length === 0) {
    return <Empty text={`Las muestras seleccionadas no tienen ${meta.label}`} />;
  }

  const W = 720, H = 380, padL = 60, padR = 20, padT = 16, padB = 32;
  const xs = values.map((v) => v.x);
  const ys = values.map((v) => v.y);
  const minX = Math.min(...xs), maxX = Math.max(...xs);
  const minY = Math.min(...ys), maxY = Math.max(...ys);
  const xRange = maxX - minX || 1;
  const yRange = maxY - minY || 1;
  const sx = (x: number) => padL + ((x - minX) / xRange) * (W - padL - padR);
  const sy = (y: number) => H - padB - ((y - minY) / yRange) * (H - padT - padB);

  return (
    <div>
      <h3 style={{ margin: "0 0 12px", fontSize: 13 }}>
        Tendencia de {meta.label} ({meta.unit}) · {values.length} puntos
      </h3>
      <svg
        width={W}
        height={H}
        style={{ background: chartBackground, borderRadius: 6 }}
        role="img"
        aria-label={`Tendencia de ${meta.label} en ${values.length} muestras. Los valores están en la tabla de abajo.`}
      >
        {[0, 0.25, 0.5, 0.75, 1].map((f) => {
          const y = minY + f * yRange;
          return (
            <g key={`hy-${f}`}>
              <line x1={padL} y1={sy(y)} x2={W - padR} y2={sy(y)} stroke="var(--border)" strokeWidth="0.5" />
              <text x={padL - 6} y={sy(y) + 3} fontSize="9" fill="var(--fg-dim)" textAnchor="end">
                {y.toFixed(1)}
              </text>
            </g>
          );
        })}
        <path
          d={values
            .map((p, i) => `${i === 0 ? "M" : "L"}${sx(p.x).toFixed(1)},${sy(p.y).toFixed(1)}`)
            .join(" ")}
          fill="none"
          stroke="var(--accent)"
          strokeWidth="1.5"
        />
        {values.map((p, i) => (
          <circle key={i} cx={sx(p.x)} cy={sy(p.y)} r="3" fill={p.color} />
        ))}
      </svg>
      <TrendTable rows={values} valueLabel={`${meta.label} (${meta.unit})`} />
    </div>
  );
}

interface TrendRow {
  sample: SampleOutputDTO;
  color: string;
  x: number;
  y: number;
}

function TrendTable({ rows, valueLabel }: { rows: TrendRow[]; valueLabel: string }) {
  const { sorted, sort, toggle } = useSortedRows(rows, {
    sample: (r) => r.sample.sampleIdentifier,
    date: (r) => r.x,
    value: (r) => r.y,
  });
  return (
    <div>
      <table style={{ marginTop: 12, fontSize: 11, borderCollapse: "collapse" }}>
        <thead>
          <tr>
            <SortHeader label="Muestra" sortKey="sample" sort={sort} onSort={toggle} style={thStyle} />
            <SortHeader label="Fecha" sortKey="date" sort={sort} onSort={toggle} style={thStyle} />
            <SortHeader label={valueLabel} sortKey="value" sort={sort} onSort={toggle} style={thStyle} />
          </tr>
        </thead>
        <tbody>
          {sorted.map((p) => (
            <tr key={p.sample.uuid}>
              <td style={tdStyle}>
                <span aria-hidden="true" style={{ color: p.color, marginRight: 6 }}>●</span>
                {p.sample.sampleIdentifier}
              </td>
              <td style={tdStyle}>{formatDateTime(p.x)}</td>
              <td style={{ ...tdStyle, fontFamily: "ui-monospace, monospace" }}>{p.y.toFixed(2)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function DualAxisStub({ samples }: { samples: SampleOutputDTO[] }) {
  return (
    <Empty
      text="Todavía no hay gráfico para este tipo de equipo"
      hint={`Elegiste ${samples.length} muestra${samples.length === 1 ? "" : "s"}. Los valores de cada una se ven en el detalle, en la pantalla Muestras.`}
    />
  );
}

// el valor de un campo como número si lo es, para que la columna ordene por valor
function numericOrText(text: string | undefined): number | string | null {
  if (text === undefined || text === "") return null;
  const n = Number(text.replace(",", "."));
  return Number.isFinite(n) ? n : text;
}

// Las columnas son los campos que declara el plugin del equipo y que traen un número en
// alguna de las muestras elegidas. No hay una lista de componentes escrita en la pantalla.
function compositionFields(samples: SampleOutputDTO[], type: InstrumentTypeOutputDTO | undefined): string[] {
  const declared = Object.keys(type?.fields ?? {});
  return declared.filter((key) => samples.some((s) => typeof numericOrText(s.extra[key]) === "number"));
}

function CompositionStub({ samples, type }: { samples: SampleOutputDTO[]; type: InstrumentTypeOutputDTO | undefined }) {
  const fields = compositionFields(samples, type);
  const { sorted, sort, toggle } = useSortedRows(samples, {
    sample: (s) => s.sampleIdentifier,
    ...Object.fromEntries(fields.map((f) => [f, (s: SampleOutputDTO) => numericOrText(s.extra[f])])),
  });
  return (
    <div>
      <h3 style={{ margin: "0 0 12px", fontSize: 13 }}>
        Composición · {samples.length} muestra{samples.length === 1 ? "" : "s"}
      </h3>
      <table style={{ width: "100%", fontSize: 12, borderCollapse: "collapse" }}>
        <thead>
          <tr>
            <SortHeader label="Muestra" sortKey="sample" sort={sort} onSort={toggle} style={thStyle} />
            {fields.map((f) => (
              <SortHeader
                key={f}
                label={type?.fields[f]?.unit ? `${type.fields[f].label || f} (${type.fields[f].unit})` : type?.fields[f]?.label || f}
                sortKey={f}
                sort={sort}
                onSort={toggle}
                style={thStyle}
              />
            ))}
          </tr>
        </thead>
        <tbody>
          {sorted.map((s) => (
            <tr key={s.uuid}>
              <td style={tdStyle}>{s.sampleIdentifier}</td>
              {fields.map((f) => (
                <td key={f} style={{ ...tdStyle, fontFamily: "ui-monospace, monospace" }}>
                  {s.extra[f] ?? "—"}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function buildCurvePoints(s: SampleOutputDTO): { pctRecovered: number; temperatureC: number }[] {
  const pts = [...s.curve];
  if (s.ibp != null) pts.unshift({ pctRecovered: 0, temperatureC: s.ibp });
  if (s.fbp != null && s.fbpVolume != null) {
    pts.push({ pctRecovered: s.fbpVolume, temperatureC: s.fbp });
  }
  return pts.sort((a, b) => a.pctRecovered - b.pctRecovered);
}

function Empty({ text, hint }: { text: string; hint?: string }) {
  return (
    <div style={{ padding: 32, textAlign: "center", color: "var(--fg-muted)", fontSize: 12 }}>
      <div>{text}</div>
      {hint && <div style={{ marginTop: 8, color: "var(--fg-dim)", fontSize: 11 }}>{hint}</div>}
    </div>
  );
}

function Legend({ items }: { items: { color: string; label: string; subtitle: string }[] }) {
  return (
    <ul style={{ listStyle: "none", padding: 0, margin: "12px 0 0", display: "flex", flexDirection: "column", gap: 6 }}>
      {items.map((it, i) => (
        <li key={i} style={{ display: "flex", alignItems: "center", gap: 8, fontSize: 11 }}>
          <span style={{ width: 14, height: 2, background: it.color, borderRadius: 1 }} />
          <span style={{ color: "var(--fg)" }}>{it.label}</span>
          <span style={{ color: "var(--fg-muted)" }}>{it.subtitle}</span>
        </li>
      ))}
    </ul>
  );
}

const thStyle: React.CSSProperties = {
  textAlign: "left",
  padding: "6px 10px",
  borderBottom: "1px solid var(--border)",
  fontSize: 10,
  fontWeight: 500,
  color: "var(--fg-muted)",
  textTransform: "uppercase",
  letterSpacing: 0.5,
};

const tdStyle: React.CSSProperties = {
  padding: "6px 10px",
  borderBottom: "1px solid var(--border)",
};
