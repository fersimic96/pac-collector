import { useEffect, useRef, useState } from "react";
import { server } from "@/adapters/ui/services";
import type { ActivityEntryDTO, ActivityLevel } from "@/domain/outputDTO/ServerOutputDTO";
import { consoleBackground } from "@/design-tokens/colors";
import { errorText } from "@/adapters/ui/useLoad";
import { useViewState } from "@/adapters/ui/viewState";
import { formatDate, formatTime } from "@/adapters/ui/dates";
import { isHidden, mergeActivity, visibleActivity } from "@/adapters/ui/activityLog";
import { ErrorNotice } from "@/presentation/components/common/Feedback";

// El registro de actividad del programa: conexiones de los equipos, muestras,
// avisos y errores.
//
// Las líneas las guarda el backend. Antes esta pantalla las armaba ella misma con
// los avisos que le llegaban mientras estaba abierta: empezaba vacía cada vez que
// se entraba, no mostraba las conexiones y, si algo fallaba sin nadie mirando, no
// quedaba a la vista. Ahora al entrar trae lo último que pasó y sigue pidiendo lo
// nuevo cada dos segundos.

// cada cuánto se piden las líneas nuevas
const REFRESH_MS = 2000;

export function LogsView() {
  const [lines, setLines] = useState<ActivityEntryDTO[]>([]);
  const [paused, setPaused] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [loaded, setLoaded] = useState(false);
  // lo que se elige en esta pantalla se conserva al ir a otra y volver
  const [filter, setFilter] = useViewState("logs.filter", "");
  const [onlyProblems, setOnlyProblems] = useViewState("logs.onlyProblems", false);
  // "limpiar" no borra nada del backend: oculta lo anterior a esta línea. Se guarda su
  // número y su hora: si el programa se reinicia, su registro vuelve a numerar desde 1,
  // y con el número solo quedaba oculto también lo nuevo.
  const [hiddenUpTo, setHiddenUpTo] = useViewState("logs.hiddenUpTo", 0);
  const [hiddenAt, setHiddenAt] = useViewState<string | null>("logs.hiddenAt", null);
  const showAll = () => {
    setHiddenUpTo(0);
    setHiddenAt(null);
  };
  const lastId = useRef(0);
  const containerRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (paused) return;
    let cancelled = false;
    const load = async () => {
      try {
        const fresh = await server.listActivity(lastId.current);
        if (cancelled) return;
        if (fresh.length > 0) {
          const newest = fresh[fresh.length - 1].id;
          // el backend se reinició: lo que se había ocultado con "limpiar" ya no existe
          if (newest < lastId.current) showAll();
          lastId.current = newest;
          setLines((prev) => mergeActivity(prev, fresh));
        }
        setError(null);
        setLoaded(true);
      } catch (e) {
        if (!cancelled) setError(errorText(e));
      }
    };
    load();
    const id = setInterval(load, REFRESH_MS);
    return () => {
      cancelled = true;
      clearInterval(id);
    };
  }, [paused]);

  const visible = visibleActivity(lines, { filter, onlyProblems, hiddenUpTo, hiddenAt });
  // hay algo que "limpiar" dejó oculto y se puede volver a mostrar
  const somethingHidden = lines.some((l) => isHidden(l, { hiddenUpTo, hiddenAt }));

  // al llegar líneas nuevas, la vista baja hasta la última
  useEffect(() => {
    const c = containerRef.current;
    if (c) c.scrollTop = c.scrollHeight;
  }, [visible.length]);

  const today = formatDate(new Date());

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 12, height: "100%" }}>
      <header style={{ display: "flex", justifyContent: "space-between", alignItems: "baseline", gap: 12, flexWrap: "wrap" }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Logs</h1>
          <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }}>
            {visible.length} línea{visible.length === 1 ? "" : "s"} · {paused ? "pausado" : "en vivo"}
          </p>
        </div>
        <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
          <label style={{ display: "flex", alignItems: "center", gap: 6, fontSize: 12, color: "var(--fg-muted)" }}>
            <input type="checkbox" checked={onlyProblems} onChange={(e) => setOnlyProblems(e.currentTarget.checked)} />
            solo avisos y errores
          </label>
          <input
            aria-label="Filtrar las líneas por texto"
            placeholder="Filtrar"
            value={filter}
            onChange={(e) => setFilter(e.currentTarget.value)}
            style={{ ...buttonStyle, width: 160, padding: "6px 10px" }}
          />
          <button type="button" onClick={() => setPaused((p) => !p)} style={buttonStyle}>
            {paused ? "▶ reanudar" : "❙❙ pausar"}
          </button>
          <button
            type="button"
            onClick={() => {
              setHiddenUpTo(lastId.current);
              setHiddenAt(lines.length > 0 ? lines[lines.length - 1].at : null);
            }}
            style={buttonStyle}
          >
            limpiar
          </button>
          {somethingHidden && (
            <button type="button" onClick={showAll} style={buttonStyle}>
              ver lo anterior
            </button>
          )}
        </div>
      </header>

      {error && <ErrorNotice message={`No se pudo leer el registro: ${error}`} />}

      <div
        ref={containerRef}
        role="log"
        aria-label="Registro de actividad"
        style={{
          flex: 1,
          background: consoleBackground,
          border: "1px solid var(--border)",
          borderRadius: "var(--radius)",
          padding: 12,
          overflow: "auto",
          fontFamily: "ui-monospace, SF Mono, Consolas, monospace",
          fontSize: 11,
          lineHeight: 1.6,
        }}
      >
        {visible.length === 0 ? (
          <div style={{ color: "var(--fg-dim)", padding: 8 }}>
            {!loaded
              ? "Leyendo el registro…"
              : lines.length === 0
                ? "Todavía no hay actividad."
                : "Ninguna línea coincide con lo elegido."}
          </div>
        ) : (
          visible.map((l) => {
            const day = formatDate(l.at);
            return (
              <div key={l.id} style={{ display: "flex", gap: 8 }}>
                <span style={{ color: "var(--fg-dim)", whiteSpace: "nowrap" }}>
                  {day === today ? "" : `${day} `}
                  {formatTime(l.at)}
                </span>
                <span style={{ color: LEVEL_COLOR[l.level], minWidth: 50 }}>[{l.level}]</span>
                <span style={{ color: "var(--fg)" }}>
                  {l.text}
                  {l.detail && <span style={{ color: "var(--fg-muted)" }}> — {l.detail}</span>}
                </span>
              </div>
            );
          })
        )}
      </div>
    </div>
  );
}

const LEVEL_COLOR: Record<ActivityLevel, string> = {
  info: "var(--accent)",
  ok: "var(--green)",
  warn: "var(--amber)",
  error: "var(--red)",
};

const buttonStyle: React.CSSProperties = {
  background: "var(--bg-elev-3)",
  border: "1px solid var(--border)",
  borderRadius: "var(--radius-sm)",
  padding: "6px 12px",
  color: "var(--fg)",
  fontSize: 12,
};
