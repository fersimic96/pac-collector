// Pantalla de Muestras: el gráfico de la curva de destilación del detalle.
import { useMemo } from "react";

export function DistillationChart({ curve }: { curve: { pctRecovered: number; temperatureC: number }[] }) {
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
