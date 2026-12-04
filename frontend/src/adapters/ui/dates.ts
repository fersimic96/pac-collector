// Fecha y hora, escritas igual en todas las pantallas y siempre en formato de
// 24 horas.
//
// Antes cada pantalla armaba el texto por su cuenta. En el detalle de una
// muestra se usaba el formato por defecto del navegador, que en español de
// Argentina es de 12 horas: las 14:50 se veían como "02:50:00", sin "p. m.".

const LOCALE = "es-AR";

const DATE: Intl.DateTimeFormatOptions = { day: "2-digit", month: "2-digit", year: "numeric" };
const TIME: Intl.DateTimeFormatOptions = { hour: "2-digit", minute: "2-digit", second: "2-digit", hourCycle: "h23" };

type DateInput = string | number | Date | null | undefined;

function toDate(value: DateInput): Date | null {
  if (value === null || value === undefined || value === "") return null;
  const date = value instanceof Date ? value : new Date(value);
  return Number.isNaN(date.getTime()) ? null : date;
}

// "29/11/2026, 14:50:00". Si no hay fecha (o no se puede leer), devuelve "fallback".
export function formatDateTime(value: DateInput, fallback = "—"): string {
  const date = toDate(value);
  return date === null ? fallback : date.toLocaleString(LOCALE, { ...DATE, ...TIME });
}

// "14:50:00"
export function formatTime(value: DateInput = new Date(), fallback = "—"): string {
  const date = toDate(value);
  return date === null ? fallback : date.toLocaleTimeString(LOCALE, TIME);
}

// "29/11/2026"
export function formatDate(value: DateInput, fallback = "—"): string {
  const date = toDate(value);
  return date === null ? fallback : date.toLocaleDateString(LOCALE, DATE);
}
