import { useCallback, useEffect, useRef, useState } from "react";

// el texto de un error para mostrarle a una persona
export function errorText(e: unknown): string {
  return e instanceof Error ? e.message : String(e);
}

// true si el pedido se canceló a propósito (porque salió uno más nuevo o se cerró la pantalla)
export function isAbort(e: unknown): boolean {
  return e instanceof DOMException && e.name === "AbortError";
}

export interface LoadState<T> {
  // lo último que se cargó bien. Si un pedido posterior falla, se conserva:
  // la pantalla no queda vacía como si no hubiera datos.
  data: T | null;
  // por qué falló el último pedido; null si anduvo
  error: string | null;
  loading: boolean;
  // vuelve a pedir (para el botón "Reintentar" y para refrescar)
  reload: () => void;
}

// Carga datos para una pantalla. Resuelve lo que cada pantalla hacía a mano, o no hacía:
//   - un pedido que falla deja un error visible, con reintento
//   - si sale un pedido nuevo, el anterior se cancela y su respuesta se ignora
//   - al cerrar la pantalla se cancela lo que estaba en curso
//
// "deps" son los valores que, al cambiar, obligan a pedir de nuevo.
export function useLoad<T>(load: (signal: AbortSignal) => Promise<T>, deps: readonly unknown[]): LoadState<T> {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [tick, setTick] = useState(0);

  // siempre la última función, sin obligar a quien llama a memorizarla
  const loadRef = useRef(load);
  loadRef.current = load;

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    loadRef
      .current(controller.signal)
      .then((value) => {
        if (controller.signal.aborted) return;
        setData(value);
        setError(null);
        setLoading(false);
      })
      .catch((e: unknown) => {
        if (controller.signal.aborted || isAbort(e)) return;
        setError(errorText(e));
        setLoading(false);
      });
    return () => controller.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick]);

  const reload = useCallback(() => setTick((t) => t + 1), []);
  return { data, error, loading, reload };
}

// devuelve el valor recién cuando dejó de cambiar durante "delayMs".
// Para no mandar un pedido por cada tecla al escribir en un filtro.
export function useDebounced<T>(value: T, delayMs: number): T {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const id = setTimeout(() => setSettled(value), delayMs);
    return () => clearTimeout(id);
  }, [value, delayMs]);
  return settled;
}
