import type { IEventRepository } from "@/application/ports/IEventRepository";
import { parseAppEvent, type AppEvent } from "@/domain/events/AppEvent";
import { apiBaseUrl } from "@/infrastructure/api/httpClient";

type Listener = (event: AppEvent) => void;

// Los avisos en vivo del backend, por UNA sola conexión para toda la aplicación.
//
// Antes cada pantalla abría su propia conexión. Ahora la conexión se abre con el
// primer interesado, se comparte entre todos y se cierra cuando no queda ninguno.
// Si se corta, se vuelve a conectar sola, esperando cada vez un poco más.
export class WebSocketEventSource implements IEventRepository {
  private readonly listeners = new Set<Listener>();
  private socket: WebSocket | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;
  private backoffMs = 500;

  subscribe(listener: Listener): () => void {
    this.listeners.add(listener);
    if (this.listeners.size === 1) this.connect();
    return () => {
      this.listeners.delete(listener);
      if (this.listeners.size === 0) this.disconnect();
    };
  }

  private url(): string {
    const base = apiBaseUrl();
    const wsBase = base
      ? base.replace(/^http/, "ws")
      : `${window.location.protocol === "https:" ? "wss" : "ws"}://${window.location.host}`;
    return `${wsBase}/api/events`;
  }

  private connect(): void {
    if (this.socket !== null || this.listeners.size === 0) return;
    const socket = new WebSocket(this.url());
    this.socket = socket;

    socket.onopen = () => {
      this.backoffMs = 500;
    };
    socket.onmessage = (msg) => {
      let raw: unknown;
      try {
        raw = JSON.parse(String(msg.data));
      } catch {
        return;
      }
      const event = parseAppEvent(raw);
      if (event === null) {
        console.warn("aviso del backend que el frontend no reconoce:", raw);
        return;
      }
      for (const listener of [...this.listeners]) listener(event);
    };
    socket.onclose = () => {
      if (this.socket !== socket) return;
      this.socket = null;
      if (this.listeners.size === 0) return;
      this.retryTimer = setTimeout(() => this.connect(), this.backoffMs);
      this.backoffMs = Math.min(this.backoffMs * 2, 30_000);
    };
    socket.onerror = () => {
      /* después de un error siempre llega onclose, que es quien reintenta */
    };
  }

  private disconnect(): void {
    if (this.retryTimer !== null) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
    const socket = this.socket;
    this.socket = null;
    try {
      socket?.close();
    } catch {
      /* ya estaba cerrada */
    }
  }
}
