import type { ActivityEntryDTO } from "@/domain/outputDTO/ServerOutputDTO";

// Lo que la pantalla Logs hace con las líneas del registro: juntar las nuevas con
// las que ya tiene y decidir cuáles se ven. Va aparte de la pantalla para poder
// probarlo solo.

// cuántas líneas conserva la pantalla; al pasar el tope se van las más viejas
export const MAX_LINES = 1000;

// agrega las líneas nuevas al final. Una línea que ya estaba (mismo número) no se repite.
export function mergeActivity(current: ActivityEntryDTO[], fresh: ActivityEntryDTO[]): ActivityEntryDTO[] {
  if (fresh.length === 0) return current;
  const lastId = current.length > 0 ? current[current.length - 1].id : 0;
  // los números volvieron atrás: el backend se reinició y su registro empezó de nuevo
  if (fresh[fresh.length - 1].id < lastId) return fresh.slice(-MAX_LINES);
  const added = fresh.filter((line) => line.id > lastId);
  if (added.length === 0) return current;
  const merged = [...current, ...added];
  return merged.length > MAX_LINES ? merged.slice(merged.length - MAX_LINES) : merged;
}

export interface ActivityView {
  // texto a buscar, sin distinguir mayúsculas; vacío = todo
  filter: string;
  // true = solo avisos y errores
  onlyProblems: boolean;
  // "limpiar": no se muestran las líneas con número menor o igual a este...
  hiddenUpTo: number;
  // ...que además sean de esa hora o anteriores (la hora de la línea donde se apretó
  // "limpiar"). El número solo no alcanza: si el programa se reinicia, su registro
  // vuelve a numerar desde 1, y lo nuevo tendría un número menor que la marca.
  hiddenAt?: string | null;
}

// true si "limpiar" dejó oculta esta línea
export function isHidden(line: ActivityEntryDTO, view: Pick<ActivityView, "hiddenUpTo" | "hiddenAt">): boolean {
  if (line.id > view.hiddenUpTo) return false;
  if (!view.hiddenAt) return true;
  // una fecha que no se puede leer no oculta nada: ante la duda, la línea se muestra
  return Date.parse(line.at) <= Date.parse(view.hiddenAt);
}

export function visibleActivity(lines: ActivityEntryDTO[], view: ActivityView): ActivityEntryDTO[] {
  const wanted = view.filter.trim().toLowerCase();
  return lines.filter((line) => {
    if (isHidden(line, view)) return false;
    if (view.onlyProblems && line.level !== "warn" && line.level !== "error") return false;
    if (wanted === "") return true;
    return line.text.toLowerCase().includes(wanted) || (line.detail ?? "").toLowerCase().includes(wanted);
  });
}
