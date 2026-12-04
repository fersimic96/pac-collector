import { useMemo, useState } from "react";

// por qué columna está ordenada una tabla
export interface SortState {
  key: string;
  descending: boolean;
}

// qué pasa al tocar el encabezado de una columna: si ya estaba ordenada por
// esa, se invierte; si era otra, se ordena por la nueva de menor a mayor
export function nextSort(current: SortState | null, key: string): SortState {
  if (current && current.key === key) return { key, descending: !current.descending };
  return { key, descending: false };
}

type SortValue = string | number | boolean | null | undefined;

// compara dos valores de una columna. Los vacíos van siempre al final, en
// cualquiera de los dos sentidos. Los textos se comparan sin distinguir
// mayúsculas y con los números por su valor ("9" antes que "10").
export function compareValues(a: SortValue, b: SortValue, descending: boolean): number {
  const emptyA = a === null || a === undefined || a === "";
  const emptyB = b === null || b === undefined || b === "";
  if (emptyA || emptyB) return emptyA === emptyB ? 0 : emptyA ? 1 : -1;

  let result: number;
  if (typeof a === "number" && typeof b === "number") result = a - b;
  else if (typeof a === "boolean" && typeof b === "boolean") result = Number(a) - Number(b);
  else result = String(a).localeCompare(String(b), "es", { numeric: true, sensitivity: "base" });
  return descending ? -result : result;
}

// devuelve una copia ordenada; no cambia la lista original. Con sort en null,
// queda el orden en que vinieron.
export function sortRows<T>(
  rows: readonly T[],
  sort: SortState | null,
  valueOf: Record<string, (row: T) => SortValue>,
): T[] {
  const get = sort ? valueOf[sort.key] : undefined;
  if (!sort || !get) return [...rows];
  return rows
    .map((row, index) => ({ row, index }))
    .sort((x, y) => compareValues(get(x.row), get(y.row), sort.descending) || x.index - y.index)
    .map((x) => x.row);
}

// orden de una tabla que se resuelve en la pantalla (todas las filas ya están cargadas)
export function useSortedRows<T>(
  rows: readonly T[],
  valueOf: Record<string, (row: T) => SortValue>,
  initial: SortState | null = null,
): { sorted: T[]; sort: SortState | null; toggle: (key: string) => void } {
  const [sort, setSort] = useState<SortState | null>(initial);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const sorted = useMemo(() => sortRows(rows, sort, valueOf), [rows, sort]);
  return { sorted, sort, toggle: (key) => setSort((s) => nextSort(s, key)) };
}
