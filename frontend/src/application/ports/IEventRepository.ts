import type { AppEvent } from "@/domain/events/AppEvent";

// los avisos en vivo del backend. subscribe devuelve la función para dejar de escuchar.
export interface IEventRepository {
  subscribe(listener: (event: AppEvent) => void): () => void;
}
