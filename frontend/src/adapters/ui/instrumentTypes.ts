import { useEffect, useState } from "react";
import { plugins } from "@/adapters/ui/services";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";

// La descripción de cada tipo de equipo, pedida al backend UNA vez y compartida
// por todas las pantallas.

type TypeMap = Record<string, InstrumentTypeOutputDTO>;

let cached: TypeMap | null = null;
let pending: Promise<TypeMap> | null = null;

function load(): Promise<TypeMap> {
  if (cached) return Promise.resolve(cached);
  pending ??= plugins
    .listInstrumentTypes()
    .then((list) => {
      cached = Object.fromEntries(list.map((t) => [t.analyzerType, t]));
      return cached;
    })
    .finally(() => {
      pending = null;
    });
  return pending;
}

// vuelve a pedir la descripción la próxima vez (por ejemplo, después de subir un plugin)
export function forgetInstrumentTypes(): void {
  cached = null;
}

// los tipos de equipo, por nombre de tipo. Vacío mientras carga o si el pedido falla.
export function useInstrumentTypes(): TypeMap {
  const [types, setTypes] = useState<TypeMap>(cached ?? {});
  useEffect(() => {
    let alive = true;
    load()
      .then((t) => {
        if (alive) setTypes(t);
      })
      .catch((e) => console.warn("no se pudo cargar la descripción de los tipos de equipo:", e));
    return () => {
      alive = false;
    };
  }, []);
  return types;
}
