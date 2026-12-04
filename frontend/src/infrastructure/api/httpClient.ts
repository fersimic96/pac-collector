// El único lugar del frontend que hace pedidos HTTP al backend.
//
// Reemplaza al "bridge" (tauriClient.ts), que imitaba a Tauri: recibía el nombre
// de un comando como texto y lo traducía a una dirección. Acá no hay comandos:
// cada repositorio llama a una función con su método y su dirección, y
// TypeScript comprueba los tipos.

// un pedido que el backend respondió con error, o que no llegó a responder
export class ApiError extends Error {
  constructor(
    // código HTTP; 0 si no hubo respuesta (backend caído, sin red)
    public readonly status: number,
    public readonly method: string,
    public readonly path: string,
    // los motivos que informó el backend, si los informó
    public readonly errors: string[],
  ) {
    super(
      status === 0
        ? errors.length > 0
          ? errors.join("; ")
          : `No se pudo conectar con el backend (${method} ${path})`
        : errors.length > 0
          ? errors.join("; ")
          : `El backend respondió ${status} (${method} ${path})`,
    );
    this.name = "ApiError";
  }

  get isNotFound(): boolean {
    return this.status === 404;
  }
}

type Method = "GET" | "POST" | "PUT" | "PATCH" | "DELETE";

// dirección base del backend. Vacía = el mismo origen que sirvió la página
// (en desarrollo, el proxy de Vite lo manda al backend).
export function apiBaseUrl(): string {
  const w = globalThis as unknown as { __PAC_API_BASE_URL__?: string };
  return w.__PAC_API_BASE_URL__ ?? "";
}

// saca los motivos del cuerpo de una respuesta de error. El backend los manda
// como { errors: [...] } o { error: "..." }.
function readErrors(body: unknown): string[] {
  if (typeof body !== "object" || body === null) return [];
  const { errors, error } = body as { errors?: unknown; error?: unknown };
  if (Array.isArray(errors)) return errors.filter((e): e is string => typeof e === "string");
  if (typeof error === "string") return [error];
  return [];
}

// cuánto se espera una respuesta antes de darla por perdida
export const REQUEST_TIMEOUT_MS = 20_000;

export interface RequestOptions {
  // para cancelar el pedido desde afuera (salió uno más nuevo, se cerró la pantalla)
  signal?: AbortSignal;
  timeoutMs?: number;
}

// hace un pedido y devuelve el cuerpo de la respuesta ya interpretado.
// Para respuestas sin cuerpo (204) devuelve undefined.
//
// Todo pedido tiene un tiempo límite: antes, si el backend no contestaba, la
// pantalla quedaba esperando para siempre.
export async function request<T>(method: Method, path: string, body?: unknown, options: RequestOptions = {}): Promise<T> {
  const timeoutMs = options.timeoutMs ?? REQUEST_TIMEOUT_MS;
  const controller = new AbortController();
  let timedOut = false;
  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeoutMs);
  const onOuterAbort = () => controller.abort();
  if (options.signal?.aborted) controller.abort();
  options.signal?.addEventListener("abort", onOuterAbort);

  let res: Response;
  try {
    res = await fetch(`${apiBaseUrl()}${path}`, {
      method,
      headers: body !== undefined ? { "Content-Type": "application/json" } : undefined,
      body: body !== undefined ? JSON.stringify(body) : undefined,
      signal: controller.signal,
    });
  } catch {
    // cancelado desde afuera: no es un error para mostrar
    if (options.signal?.aborted) throw new DOMException("pedido cancelado", "AbortError");
    if (timedOut)
      throw new ApiError(0, method, path, [`El backend no respondió en ${Math.round(timeoutMs / 1000)} segundos (${method} ${path})`]);
    throw new ApiError(0, method, path, []);
  } finally {
    clearTimeout(timer);
    options.signal?.removeEventListener("abort", onOuterAbort);
  }

  const isJson = (res.headers.get("content-type") ?? "").includes("application/json");
  if (!res.ok) {
    const errorBody: unknown = isJson ? await res.json().catch(() => null) : null;
    throw new ApiError(res.status, method, path, readErrors(errorBody));
  }
  if (res.status === 204 || !isJson) return undefined as T;
  return (await res.json()) as T;
}

// codifica un valor para ponerlo dentro de una dirección
export function seg(value: string): string {
  return encodeURIComponent(value);
}
