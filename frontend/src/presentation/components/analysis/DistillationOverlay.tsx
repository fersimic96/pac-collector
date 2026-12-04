// Pantalla de Análisis: las curvas de destilación de las muestras elegidas, superpuestas.
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { chartBackground } from "@/design-tokens/colors";
import { type Picked } from "@/presentation/components/analysis/types";

export function DistillationOverlay({ picked }: { picked: Picked[] }) {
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

function buildCurvePoints(s: SampleOutputDTO): { pctRecovered: number; temperatureC: number }[] {
  const pts = [...s.curve];
  if (s.ibp != null) pts.unshift({ pctRecovered: 0, temperatureC: s.ibp });
  if (s.fbp != null && s.fbpVolume != null) {
    pts.push({ pctRecovered: s.fbpVolume, temperatureC: s.fbp });
  }
  return pts.sort((a, b) => a.pctRecovered - b.pctRecovered);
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
