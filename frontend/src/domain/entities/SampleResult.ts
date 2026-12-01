import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";

// Qué mostrar como resultado de una muestra, según la descripción de su tipo de
// equipo que entrega el backend. No hay nombres de equipos ni de campos escritos
// acá: todo sale de "type".

export interface PrimaryValue {
  key: string;
  label: string;
  unit: string;
  // el texto tal como lo mandó el equipo
  text: string;
  // el mismo valor como número, o null si no es un número
  value: number | null;
}

function withUnit(text: string, unit: string): string {
  return unit ? `${text} ${unit}` : text;
}

// el valor del resultado principal: el primero de los campos posibles que tenga dato
export function primaryValue(sample: SampleOutputDTO, type: InstrumentTypeOutputDTO | undefined): PrimaryValue | null {
  if (!type) return null;
  for (const key of type.primaryKeys) {
    const text = sample.extra[key];
    if (text === undefined || text === null || text.trim() === "") continue;
    const value = Number.parseFloat(text);
    return {
      key,
      label: type.primaryLabel || type.fields[key]?.label || key,
      unit: type.primaryUnit || type.fields[key]?.unit || "",
      text: text.trim(),
      value: Number.isFinite(value) ? value : null,
    };
  }
  return null;
}

// el resultado en una línea, para la lista de muestras
export function primaryResultText(sample: SampleOutputDTO, type: InstrumentTypeOutputDTO | undefined): string {
  if (type?.visualization === "distillation") {
    const ibp = sample.ibp?.toFixed(1);
    const fbp = sample.fbp?.toFixed(1);
    if (ibp && fbp) return `IBP ${ibp} / FBP ${fbp} °C`;
    if (ibp) return `IBP ${ibp} °C`;
    if (fbp) return `FBP ${fbp} °C`;
    return "—";
  }
  const primary = primaryValue(sample, type);
  return primary ? `${primary.label} ${withUnit(primary.text, primary.unit)}` : "—";
}

// las filas del bloque "Resultados" del detalle de una muestra
export function resultRows(
  sample: SampleOutputDTO,
  type: InstrumentTypeOutputDTO | undefined,
): Array<[label: string, value: string]> {
  const rows: Array<[string, string]> = [];
  const add = (label: string, value: number | null, unit: string) => {
    if (value !== null && value !== undefined) rows.push([label, withUnit(value.toFixed(1), unit)]);
  };

  if (type?.visualization === "distillation") {
    add("IBP", sample.ibp, "°C");
    add("FBP", sample.fbp, "°C");
    add("Residuo", sample.residue, "%");
    add("Recovery", sample.recovery, "%");
    add("Volumen FBP", sample.fbpVolume, "%");
    return rows;
  }

  // los campos del grupo "Resultado" de la especificación, con su etiqueta y unidad
  const seen = new Set<string>();
  const primary = primaryValue(sample, type);
  if (primary) {
    rows.push([primary.label, withUnit(primary.text, primary.unit)]);
    seen.add(primary.key);
  }
  for (const [key, meta] of Object.entries(type?.fields ?? {})) {
    if (seen.has(key) || !meta.group.startsWith("Resultado")) continue;
    const text = sample.extra[key];
    if (text === undefined || text.trim() === "") continue;
    rows.push([meta.label || key, withUnit(text.trim(), meta.unit)]);
    seen.add(key);
  }
  return rows;
}

// los campos de "extra" que ya se mostraron como resultado
export function resultKeys(sample: SampleOutputDTO, type: InstrumentTypeOutputDTO | undefined): Set<string> {
  const keys = new Set<string>();
  if (!type || type.visualization === "distillation") return keys;
  const primary = primaryValue(sample, type);
  if (primary) keys.add(primary.key);
  for (const [key, meta] of Object.entries(type.fields)) {
    if (meta.group.startsWith("Resultado") && (sample.extra[key] ?? "").trim() !== "") keys.add(key);
  }
  return keys;
}
