import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { PollDeviceStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";

// El estado de un equipo, tal como se muestra. Hay UNA sola regla, que usan el
// panel y la pantalla Equipos: antes cada pantalla lo resolvía por su cuenta y
// el mismo equipo figuraba "conectado" en una y "offline" en la otra.

export type StateTone = "on" | "off" | "warn" | "error" | "muted";

export interface InstrumentStateView {
  label: string;
  tone: StateTone;
  // explicación para quien pasa el mouse por encima; null si el texto alcanza
  hint: string | null;
  // true si el equipo tiene un resultado para entregar pero "leer resultados" está apagado
  readingOff: boolean;
}

function state(label: string, tone: StateTone, hint: string | null = null, readingOff = false): InstrumentStateView {
  return { label, tone, hint, readingOff };
}

// poll: lo que se sabe del equipo si se lo consulta. pollRunning: si la consulta a equipos está corriendo.
export function instrumentState(
  inst: InstrumentOutputDTO,
  poll: PollDeviceStatusDTO | undefined,
  pollRunning: boolean,
): InstrumentStateView {
  if (!inst.enabled) return state("deshabilitado", "muted");

  if (inst.connection === "poll") {
    if (!pollRunning) {
      return state("consulta detenida", "off", "La consulta a equipos no está corriendo. Se inicia desde la pantalla Equipos.");
    }
    if (!poll) return state("sin consultar", "off", "Este equipo todavía no entró en la consulta.");
    if (poll.lastError) return state("sin conexión", "error", poll.lastError);
    if (!poll.connected) return state("conectando", "off");
    if (poll.pendingResult && !inst.pollReadResults) {
      return state(
        "resultado pendiente — lectura apagada",
        "warn",
        'El equipo tiene un resultado para entregar, pero "Leer los resultados del equipo" está apagado: no se le pide.',
        true,
      );
    }
    return state(poll.pendingResult ? "resultado pendiente" : "conectado", "on");
  }

  if (inst.online) return state("en línea", "on");
  return state(
    "sin señal",
    "off",
    inst.addressUnavailable
      ? "En Docker Desktop no se puede saber qué equipo manda cada aviso: de este equipo solo se sabe cuando manda un resultado."
      : null,
  );
}

// la dirección del equipo, o por qué no hay una para mostrar
export function addressText(inst: InstrumentOutputDTO): { text: string; hint: string | null } {
  if (inst.lastIp) return { text: inst.lastIp, hint: null };
  if (inst.addressUnavailable) {
    return {
      text: "no disponible",
      hint: "En Docker Desktop todos los equipos llegan desde la misma dirección interna, que no es la de ninguno.",
    };
  }
  return { text: "—", hint: null };
}
