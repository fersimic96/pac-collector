// Pantalla de Análisis: para los equipos que dan un solo valor, su evolución en el tiempo y la tabla.
import { useSortedRows } from "@/adapters/ui/sorting";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { chartBackground } from "@/design-tokens/colors";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { primaryValue } from "@/domain/entities/SampleResult";
import { SortHeader } from "@/presentation/components/common/Feedback";
import { formatDateTime } from "@/adapters/ui/dates";
import { Empty } from "@/presentation/components/analysis/Empty";
import { type Picked } from "@/presentation/components/analysis/types";
import { tdStyle, thStyle } from "@/presentation/components/analysis/styles";

export function ScalarTrend({ picked, type }: { picked: Picked[]; type: InstrumentTypeOutputDTO | undefined }) {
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
