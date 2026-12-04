import type { RouteSaveResult } from "@/application/ports/IInstrumentRepository";

// Lo que la pantalla de Configuración dice sobre las muestras de un equipo que
// esperan su carpeta destino: las que llegaron cuando todavía no tenía una.
// Va aparte de la pantalla para poder probarlo solo.

// cómo terminó la última bajada de un equipo (viene en el aviso folder_delivery_finished)
export interface FolderDeliveryNotice {
  serial: string;
  // cuántas quedaron escritas en la carpeta
  written: number;
  // 1 si se cortó por una falla
  failed: number;
  // cuántas siguen esperando
  remaining: number;
  // el motivo de la falla
  error: string | null;
}

export interface NoticeLine {
  // ok = salió bien; warn = hay algo para revisar; error = no se guardó
  tone: "ok" | "warn" | "error";
  text: string;
}

// lo que contestó el backend al guardar la salida de un equipo, como líneas para mostrar
// debajo de la carpeta: los motivos si no la guardó, o los avisos si la guardó
export function routeSaveLines(result: RouteSaveResult): NoticeLine[] {
  return result.saved
    ? result.warnings.map((text) => ({ tone: "warn" as const, text }))
    : result.reasons.map((text) => ({ tone: "error" as const, text: `No se guardó. ${text}` }));
}

const samples = (n: number) => (n === 1 ? "1 muestra" : `${n} muestras`);

// cuántas esperan, y qué va a pasar con ellas. null si no hay ninguna.
// hasFolder: el equipo ya tiene formato y carpeta cargados.
export function waitingLine(count: number, hasFolder: boolean): NoticeLine | null {
  if (count <= 0) return null;
  const one = count === 1;
  if (!hasFolder) {
    return {
      tone: "warn",
      text:
        `${samples(count)} de este equipo ${one ? "espera" : "esperan"} carpeta: ` +
        `${one ? "llegó" : "llegaron"} cuando todavía no tenía una. ` +
        `Cuando la cargues, ${one ? "baja sola" : "bajan solas"} a esa carpeta` +
        (one ? "." : ", de la más vieja a la más nueva."),
    };
  }
  return {
    tone: "warn",
    text:
      `${samples(count)} de este equipo todavía no ${one ? "bajó" : "bajaron"} a la carpeta. ` +
      "Se vuelve a intentar al guardar la carpeta y al iniciar el programa.",
  };
}

// qué pasó en la última bajada
export function deliveryLine(d: FolderDeliveryNotice): NoticeLine {
  const down = d.written === 1 ? "Bajó 1 muestra a la carpeta" : `Bajaron ${d.written} muestras a la carpeta`;
  if (d.failed <= 0) return { tone: "ok", text: `${down}.` };
  const reason = d.error ?? "sin detalle";
  const left = d.remaining === 1 ? "Queda 1 esperando" : `Quedan ${d.remaining} esperando`;
  return {
    tone: "warn",
    text:
      d.written > 0
        ? `${down} y después falló: ${reason}. ${left}.`
        : `No se pudo escribir en la carpeta: ${reason}. ${left}.`,
  };
}
