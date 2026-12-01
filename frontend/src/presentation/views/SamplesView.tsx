import { useEffect, useState, useMemo } from "react";
import { events, samples as repo } from "@/adapters/ui/services";
import { useViewState } from "@/adapters/ui/viewState";
import { errorText, isAbort, useDebounced, useLoad } from "@/adapters/ui/useLoad";
import { nextSort, type SortState } from "@/adapters/ui/sorting";
import type { SampleFiltersInputDTO as SampleFilters, SampleSortKey } from "@/application/inputDTO/SampleFiltersInputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { primaryResultText, resultKeys, resultRows } from "@/domain/entities/SampleResult";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { ErrorNotice, SortHeader } from "@/presentation/components/common/Feedback";

const PAGE_SIZE = 50;

// cuánto se espera después de la última tecla antes de buscar
const FILTER_DELAY_MS = 350;

// de fábrica: lo más nuevo arriba
const DEFAULT_SORT: SortState = { key: "received", descending: true };

// columnas de la tabla. Las que tienen clave se ordenan en el backend, sobre TODAS
// las muestras y no solo sobre la página que se ve. "Resultado" no tiene: depende
// del tipo de equipo y no es una columna de la base.
const COLUMNS: Array<{ label: string; sortKey?: SampleSortKey }> = [
  { label: "Recibido", sortKey: "received" },
  { label: "Equipo", sortKey: "serial" },
  { label: "Muestra", sortKey: "sample" },
  { label: "Operador", sortKey: "operator" },
  { label: "Programa", sortKey: "program" },
  { label: "Resultado" },
];

export function SamplesView() {
  // filtros, orden, página y muestra elegida se guardan fuera de la pantalla: al ir a
  // otra pantalla y volver, siguen como se dejaron
  const [offset, setOffset] = useViewState("samples.offset", 0);
  const [filters, setFilters] = useViewState<SampleFilters>("samples.filters", {});
  const [sort, setSort] = useViewState<SortState>("samples.sort", DEFAULT_SORT);
  const [selectedUuid, setSelectedUuid] = useViewState<string | null>("samples.selectedUuid", null);

  // lo que se está escribiendo. Recién pasa a "filters" (y sale el pedido) cuando
  // se deja de escribir: antes salía un pedido por cada tecla.
  const [typed, setTyped] = useState({ serial: filters.serial ?? "", operator: filters.operator ?? "" });
  const settled = useDebounced(typed, FILTER_DELAY_MS);
  useEffect(() => {
    const serial = settled.serial.trim() || null;
    const operator = settled.operator.trim() || null;
    if (serial === (filters.serial ?? null) && operator === (filters.operator ?? null)) return;
    setOffset(0);
    setFilters({ ...filters, serial, operator });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settled]);

  // si sale un pedido nuevo, el anterior se cancela (useLoad)
  const { data: page, error, loading, reload } = useLoad(
    (signal) =>
      repo.listPaginated(
        { ...filters, sortBy: sort.key as SampleSortKey, descending: sort.descending },
        offset,
        PAGE_SIZE,
        signal,
      ),
    [filters, offset, sort],
  );

  useEffect(() => {
    return events.subscribe((e) => {
      // una muestra nueva solo cambia lo que se ve si se está en la primera página
      if (e.type === "sample_received" && offset === 0) reload();
    });
  }, [offset, reload]);

  const total = page?.total ?? 0;
  const items = page?.items ?? [];
  const filtering = Boolean(filters.serial || filters.operator);

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16, height: "100%" }}>
      <header style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between" }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Muestras</h1>
          <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }} aria-live="polite">
            {total} {total === 1 ? "muestra" : "muestras"} · página {Math.floor(offset / PAGE_SIZE) + 1}
            {loading ? " · buscando…" : ""}
          </p>
        </div>
        <FilterBar typed={typed} onChange={setTyped} />
      </header>

      {error && <ErrorNotice message={`No se pudieron cargar las muestras: ${error}`} onRetry={reload} />}

      <div
        style={{
          display: "grid",
          gridTemplateColumns: selectedUuid ? "1fr 420px" : "1fr",
          gap: 16,
          flex: 1,
          minHeight: 0,
        }}
      >
        <div
          style={{
            background: "var(--bg-elev-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--radius)",
            overflow: "hidden",
            display: "flex",
            flexDirection: "column",
          }}
        >
          {page === null ? (
            <Empty text={error ? "No hay datos para mostrar" : "Cargando…"} />
          ) : items.length === 0 ? (
            filtering ? (
              <Empty
                text="Ninguna muestra coincide con el filtro"
                hint="El filtro busca en cualquier parte del número de serie o del operador."
              />
            ) : (
              <Empty text="Sin muestras todavía" hint="Cuando llegue una corrida del equipo va a aparecer acá." />
            )
          ) : (
            <SampleTable
              items={items}
              selectedUuid={selectedUuid}
              onSelect={setSelectedUuid}
              sort={sort}
              onSort={(key) => {
                setOffset(0);
                setSort(nextSort(sort, key));
              }}
            />
          )}
          <Pagination offset={offset} limit={PAGE_SIZE} total={total} onChange={setOffset} />
        </div>

        {selectedUuid && <SampleDetailPanel uuid={selectedUuid} onClose={() => setSelectedUuid(null)} />}
      </div>
    </div>
  );
}

function FilterBar({
  typed,
  onChange,
}: {
  typed: { serial: string; operator: string };
  onChange: (t: { serial: string; operator: string }) => void;
}) {
  return (
    <div role="search" style={{ display: "flex", gap: 8 }}>
      <input
        type="search"
        aria-label="Filtrar por número de serie"
        placeholder="Serie contiene…"
        value={typed.serial}
        onChange={(e) => onChange({ ...typed, serial: e.currentTarget.value })}
        style={inputStyle}
      />
      <input
        type="search"
        aria-label="Filtrar por operador"
        placeholder="Operador contiene…"
        value={typed.operator}
        onChange={(e) => onChange({ ...typed, operator: e.currentTarget.value })}
        style={inputStyle}
      />
    </div>
  );
}

const inputStyle: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "6px 10px",
  color: "var(--fg)",
  fontSize: 12,
  width: 160,
};

function SampleTable({
  items,
  selectedUuid,
  onSelect,
  sort,
  onSort,
}: {
  items: SampleOutputDTO[];
  selectedUuid: string | null;
  onSelect: (uuid: string | null) => void;
  sort: SortState;
  onSort: (key: string) => void;
}) {
  const types = useInstrumentTypes();
  return (
    <div style={{ overflow: "auto", flex: 1 }}>
      <table style={{ width: "100%", borderCollapse: "collapse", fontSize: 12 }}>
        <thead>
          <tr>
            {COLUMNS.map((c) => (
              <SortHeader
                key={c.label}
                label={c.label}
                sortKey={c.sortKey}
                sort={sort}
                onSort={onSort}
                style={{
                  textAlign: "left",
                  padding: "10px 12px",
                  borderBottom: "1px solid var(--border)",
                  fontSize: 11,
                  fontWeight: 500,
                  color: "var(--fg-muted)",
                  position: "sticky",
                  top: 0,
                  background: "var(--bg-elev-2)",
                }}
              />
            ))}
          </tr>
        </thead>
        <tbody>
          {items.map((s) => {
            const active = s.uuid === selectedUuid;
            const received = new Date(s.receivedAt).toLocaleString("es-AR", { dateStyle: "short", timeStyle: "medium" });
            return (
              <tr
                key={s.uuid}
                // el clic en cualquier parte de la fila es una comodidad para el mouse;
                // con teclado se usa el botón de la primera celda
                onClick={() => onSelect(active ? null : s.uuid)}
                style={{
                  cursor: "pointer",
                  background: active ? "var(--bg-elev-3)" : "transparent",
                  transition: "background 80ms ease",
                }}
                onMouseEnter={(e) => {
                  if (!active) (e.currentTarget.style.background = "var(--bg-elev-3)");
                }}
                onMouseLeave={(e) => {
                  if (!active) (e.currentTarget.style.background = "transparent");
                }}
              >
                <Td>
                  <button
                    type="button"
                    className="pac-row-button"
                    aria-pressed={active}
                    aria-label={`${active ? "Cerrar" : "Ver"} el detalle de la muestra ${s.sampleIdentifier}, recibida ${received}`}
                    onClick={(e) => {
                      e.stopPropagation();
                      onSelect(active ? null : s.uuid);
                    }}
                  >
                    {received}
                  </button>
                </Td>
                <Td mono>{s.serial} · {s.analyzerType}</Td>
                <Td>{s.sampleIdentifier}</Td>
                <Td>{s.operator ?? "—"}</Td>
                <Td>{s.program ?? "—"}</Td>
                <Td mono>{primaryResultText(s, types[s.analyzerType])}</Td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function Td({ children, mono }: { children: React.ReactNode; mono?: boolean }) {
  return (
    <td
      style={{
        padding: "8px 12px",
        borderBottom: "1px solid var(--border)",
        fontFamily: mono ? "ui-monospace, SF Mono, Consolas, monospace" : undefined,
        whiteSpace: "nowrap",
      }}
    >
      {children}
    </td>
  );
}

function Pagination({
  offset,
  limit,
  total,
  onChange,
}: {
  offset: number;
  limit: number;
  total: number;
  onChange: (o: number) => void;
}) {
  const page = Math.floor(offset / limit) + 1;
  const totalPages = Math.max(1, Math.ceil(total / limit));
  return (
    <div
      style={{
        padding: 8,
        display: "flex",
        gap: 8,
        alignItems: "center",
        justifyContent: "flex-end",
        borderTop: "1px solid var(--border)",
        fontSize: 11,
        color: "var(--fg-muted)",
      }}
    >
      <button type="button" onClick={() => onChange(Math.max(0, offset - limit))} disabled={offset === 0} style={btnStyle}>
        ← anterior
      </button>
      <span>
        {page} / {totalPages}
      </span>
      <button
        type="button"
        onClick={() => onChange(offset + limit)}
        disabled={offset + limit >= total}
        style={btnStyle}
      >
        siguiente →
      </button>
    </div>
  );
}

const btnStyle: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "4px 10px",
  color: "var(--fg)",
  fontSize: 11,
};

function Empty({ text, hint }: { text: string; hint?: string }) {
  return (
    <div style={{ padding: 32, textAlign: "center", color: "var(--fg-muted)", fontSize: 12 }}>
      <div>{text}</div>
      {hint && <div style={{ marginTop: 6, color: "var(--fg-dim)", fontSize: 11 }}>{hint}</div>}
    </div>
  );
}

// en qué está la carga del detalle
type DetailState =
  | { kind: "loading" }
  | { kind: "missing" }
  | { kind: "error"; message: string }
  | { kind: "ready"; sample: SampleOutputDTO };

function SampleDetailPanel({ uuid, onClose }: { uuid: string; onClose: () => void }) {
  const types = useInstrumentTypes();
  const [state, setState] = useState<DetailState>({ kind: "loading" });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setState({ kind: "loading" });
    repo
      .getByUuid(uuid, controller.signal)
      // el repositorio devuelve null cuando el backend dice que no existe
      .then((found) => {
        if (!controller.signal.aborted) setState(found ? { kind: "ready", sample: found } : { kind: "missing" });
      })
      .catch((e: unknown) => {
        if (!controller.signal.aborted && !isAbort(e)) setState({ kind: "error", message: errorText(e) });
      });
    return () => controller.abort();
  }, [uuid, attempt]);

  if (state.kind !== "ready") {
    return (
      <aside
        aria-label="Detalle de la muestra"
        style={{
          background: "var(--bg-elev-2)",
          border: "1px solid var(--border)",
          borderRadius: "var(--radius)",
          padding: 16,
          color: "var(--fg-muted)",
          fontSize: 12,
          display: "flex",
          flexDirection: "column",
          gap: 12,
          alignItems: "flex-start",
        }}
      >
        {state.kind === "loading" && <span>Cargando…</span>}
        {state.kind === "missing" && (
          <span role="alert">
            Esta muestra ya no existe. Puede haberse borrado, o el identificador quedó de una sesión anterior.
          </span>
        )}
        {state.kind === "error" && (
          <ErrorNotice
            message={`No se pudo cargar la muestra: ${state.message}`}
            onRetry={() => setAttempt((n) => n + 1)}
          />
        )}
        {state.kind !== "loading" && (
          <button type="button" onClick={onClose} style={btnStyle}>
            Cerrar
          </button>
        )}
      </aside>
    );
  }
  const sample = state.sample;
  return (
    <aside
      aria-label="Detalle de la muestra"
      style={{
        background: "var(--bg-elev-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--radius)",
        overflow: "auto",
        display: "flex",
        flexDirection: "column",
      }}
    >
      <header
        style={{
          padding: "12px 16px",
          borderBottom: "1px solid var(--border)",
          display: "flex",
          justifyContent: "space-between",
          alignItems: "center",
        }}
      >
        <strong style={{ fontSize: 13 }}>
          Muestra {sample.sampleIdentifier}
        </strong>
        <button type="button" onClick={onClose} aria-label="Cerrar el detalle" style={{ ...btnStyle, padding: "2px 8px" }}>×</button>
      </header>
      <div style={{ padding: 16, fontSize: 12 }}>
        <Section title="Identificación">
          <KV label="Equipo" value={`${sample.serial} (${sample.analyzerType})`} />
          <KV label="Operador" value={sample.operator ?? "—"} />
          <KV label="Programa" value={sample.program ?? "—"} />
          <KV label="Inicio" value={sample.startAt ? new Date(sample.startAt).toLocaleString("es-AR") : "—"} />
          <KV label="Fin" value={sample.endAt ? new Date(sample.endAt).toLocaleString("es-AR") : "—"} />
        </Section>
        {sample.warnings.length > 0 && (
          <Section title="Avisos de lectura">
            <ul role="alert" style={{ margin: 0, paddingLeft: 16, color: "var(--amber)" }}>
              {sample.warnings.map((w) => (
                <li key={w}>{w}</li>
              ))}
            </ul>
          </Section>
        )}
        <Section title="Resultados">
          <ResultsByType sample={sample} type={types[sample.analyzerType]} />
        </Section>
        {sample.curve.length > 0 && (
          <Section title={`Curva (${sample.curve.length} puntos)`}>
            <DistillationChart curve={sample.curve} />
          </Section>
        )}
        {sample.extra && Object.keys(sample.extra).length > 0 && (
          <Section title="Datos adicionales">
            <ExtraFields extra={sample.extra} units={sample.units} skip={resultKeys(sample, types[sample.analyzerType])} />
          </Section>
        )}
      </div>
    </aside>
  );
}

function Section({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <div style={{ marginBottom: 16 }}>
      <div
        style={{
          fontSize: 11,
          fontWeight: 500,
          color: "var(--fg-muted)",
          textTransform: "uppercase",
          letterSpacing: 0.5,
          marginBottom: 8,
        }}
      >
        {title}
      </div>
      {children}
    </div>
  );
}

function KV({ label, value }: { label: string; value: string }) {
  return (
    <div style={{ display: "flex", justifyContent: "space-between", padding: "4px 0", fontSize: 12 }}>
      <span style={{ color: "var(--fg-muted)" }}>{label}</span>
      <span style={{ fontFamily: "ui-monospace, SF Mono, Consolas, monospace" }}>{value}</span>
    </div>
  );
}

function ResultsByType({ sample, type }: { sample: SampleOutputDTO; type: InstrumentTypeOutputDTO | undefined }) {
  // qué mostrar lo dice la descripción del tipo de equipo que entrega el backend
  if (!type) {
    return (
      <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>
        No hay un plugin que describa el tipo <code>{sample.analyzerType}</code>. Los datos están abajo, en "Datos adicionales".
      </div>
    );
  }
  return <KVList rows={resultRows(sample, type)} />;
}

function KVList({ rows }: { rows: Array<[string, string | null]> }) {
  const visible = rows.filter(([, v]) => v != null && v !== "");
  if (visible.length === 0) {
    return <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Sin datos.</div>;
  }
  return (
    <>
      {visible.map(([k, v]) => (
        <KV key={k} label={k} value={v as string} />
      ))}
    </>
  );
}

function ExtraFields({ extra, units, skip }: { extra: Record<string, string>; units: Record<string, string>; skip: Set<string> }) {
  // no se repiten los campos que ya se mostraron como resultado, ni la curva en crudo
  const SKIP = new Set([...skip, "hpgl_curve"]);
  const visible = Object.entries(extra).filter(([k, v]) => !SKIP.has(k) && v !== "");
  if (visible.length === 0) {
    return null;
  }
  return (
    <>
      {visible.map(([k, v]) => (
        // la unidad es la que informó el equipo para ese valor, si informó alguna
        <KV key={k} label={k} value={units[k] ? `${v} ${units[k]}` : v} />
      ))}
    </>
  );
}

function DistillationChart({ curve }: { curve: { pctRecovered: number; temperatureC: number }[] }) {
  if (curve.length === 0) return <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>(sin curva)</div>;
  const W = 360, H = 160, pad = 24;
  const ys = curve.map((p) => p.temperatureC);
  const minX = 0, maxX = 100;
  const minY = Math.min(...ys), maxY = Math.max(...ys);
  const sx = (v: number) => pad + ((v - minX) / (maxX - minX)) * (W - 2 * pad);
  const sy = (v: number) => H - pad - ((v - minY) / (maxY - minY || 1)) * (H - 2 * pad);
  const path = useMemo(
    () =>
      curve
        .map((p, i) => `${i === 0 ? "M" : "L"}${sx(p.pctRecovered).toFixed(1)},${sy(p.temperatureC).toFixed(1)}`)
        .join(" "),
    [curve],
  );
  return (
    <svg width={W} height={H} style={{ display: "block" }} role="img" aria-label={`Curva de destilación, ${curve.length} puntos, de ${minY.toFixed(0)} a ${maxY.toFixed(0)} grados`}>
      <rect x={pad} y={pad} width={W - 2 * pad} height={H - 2 * pad} fill="none" stroke="var(--border)" />
      <path d={path} fill="none" stroke="var(--accent)" strokeWidth="1.5" />
      {curve.map((p, i) => (
        <circle key={i} cx={sx(p.pctRecovered)} cy={sy(p.temperatureC)} r="1.5" fill="var(--accent)" />
      ))}
      <text x={pad} y={H - 6} fontSize="9" fill="var(--fg-dim)">0%</text>
      <text x={W - pad - 18} y={H - 6} fontSize="9" fill="var(--fg-dim)">100%</text>
      <text x={4} y={pad + 4} fontSize="9" fill="var(--fg-dim)">{maxY.toFixed(0)}°</text>
      <text x={4} y={H - pad - 2} fontSize="9" fill="var(--fg-dim)">{minY.toFixed(0)}°</text>
    </svg>
  );
}
