// Qué color le toca a cada muestra elegida para comparar.
//
// Es la ÚNICA fuente del color: la lista de muestras y el gráfico lo leen de
// acá. Antes cada uno lo calculaba por su cuenta (uno por orden de selección y
// el otro por orden de la lista) y, con dos o más muestras, podían no coincidir.

// muestra → color. Una muestra conserva su color mientras siga elegida,
// aunque se saquen o agreguen otras.
export type ColorSelection = ReadonlyMap<string, string>;

// saca la muestra si ya estaba; si no, la agrega con el primer color libre.
// Si no quedan colores, no cambia nada.
export function toggleSelection(current: ColorSelection, uuid: string, palette: readonly string[]): ColorSelection {
  const next = new Map(current);
  if (next.has(uuid)) {
    next.delete(uuid);
    return next;
  }
  const used = new Set(next.values());
  const free = palette.find((color) => !used.has(color));
  if (free === undefined) return current;
  next.set(uuid, free);
  return next;
}
