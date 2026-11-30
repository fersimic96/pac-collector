// Pantalla de Muestras: el panel de la derecha con el detalle de una muestra.
// Pide la muestra por su identificador y arma las secciones con las piezas de DetailParts.
import { useEffect, useState } from "react";
import { samples as repo } from "@/adapters/ui/services";
import { errorText, isAbort } from "@/adapters/ui/useLoad";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { resultKeys } from "@/domain/entities/SampleResult";
import { Correction } from "@/domain/entities/Correction";
import { CorrectionSection } from "@/presentation/components/samples/CorrectionSection";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { formatDateTime } from "@/adapters/ui/dates";
import { DistillationChart } from "@/presentation/components/samples/DistillationChart";
import { ExtraFields, KV, ResultsByType, Section } from "@/presentation/components/samples/DetailParts";
import { btnStyle } from "@/presentation/components/samples/styles";

// en qué está la carga del detalle
type DetailState =
  | { kind: "loading" }
  | { kind: "missing" }
  | { kind: "error"; message: string }
  | { kind: "ready"; sample: SampleOutputDTO };

export function SampleDetailPanel({
  uuid,
  onClose,
  onChanged,
}: {
  uuid: string;
  onClose: () => void;
  // la muestra cambió desde este panel (se liberó una retenida): hay que refrescar la lista
  onChanged?: () => void;
}) {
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
  // los resultados que se muestran son los que se informan: los corregidos, si los tiene
  const shown = Correction.reported(sample);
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
          <KV label="Inicio" value={formatDateTime(sample.startAt)} />
          <KV label="Fin" value={formatDateTime(sample.endAt)} />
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
        <CorrectionSection
          sample={sample}
          onReviewed={(updated) => {
            setState({ kind: "ready", sample: updated });
            onChanged?.();
          }}
        />
        <Section title="Resultados">
          <ResultsByType sample={shown} type={types[sample.analyzerType]} />
        </Section>
        {sample.curve.length > 0 && (
          <Section title={`Curva (${sample.curve.length} puntos)`}>
            <DistillationChart curve={sample.curve} />
          </Section>
        )}
        {sample.extra && Object.keys(sample.extra).length > 0 && (
          <Section title="Datos adicionales">
            <ExtraFields extra={shown.extra} units={sample.units} skip={resultKeys(shown, types[sample.analyzerType])} />
          </Section>
        )}
      </div>
    </aside>
  );
}
