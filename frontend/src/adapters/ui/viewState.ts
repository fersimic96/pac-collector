import { useCallback, useSyncExternalStore } from "react";

// Estado de pantalla que tiene que sobrevivir a un cambio de pantalla.
//
// App.tsx muestra una sola pantalla por vez y destruye las demás: lo que una
// pantalla guarda con useState se pierde al salir de ella. Lo que se guarda acá
// vive mientras la aplicación esté abierta, así que al volver está como se dejó
// (por ejemplo, los filtros de Muestras).

const values = new Map<string, unknown>();
const listeners = new Map<string, Set<() => void>>();

function subscribeTo(key: string, listener: () => void): () => void {
  let set = listeners.get(key);
  if (!set) {
    set = new Set();
    listeners.set(key, set);
  }
  set.add(listener);
  return () => {
    set.delete(listener);
  };
}

// igual que useState, pero el valor queda guardado bajo "key" aunque la pantalla se destruya
export function useViewState<T>(key: string, initial: T): [T, (next: T) => void] {
  if (!values.has(key)) values.set(key, initial);

  const subscribe = useCallback((listener: () => void) => subscribeTo(key, listener), [key]);
  const value = useSyncExternalStore(subscribe, () => values.get(key) as T);

  const set = useCallback(
    (next: T) => {
      values.set(key, next);
      for (const listener of listeners.get(key) ?? []) listener();
    },
    [key],
  );

  return [value, set];
}

// borra todo lo guardado. Para los tests.
export function resetViewState(): void {
  values.clear();
  for (const set of listeners.values()) for (const listener of set) listener();
}
