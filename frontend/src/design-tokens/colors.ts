// Los colores de la aplicación que no están en las variables de globals.css.
// Las pantallas no escriben colores a mano: los toman de acá o de una variable CSS.

// una serie de colores distinguibles entre sí, para dibujar varias curvas juntas.
// Los cuatro primeros son los mismos que --accent, --green, --amber y --red.
export const chartPalette: readonly string[] = [
  "#3b82f6",
  "#10b981",
  "#f59e0b",
  "#ef4444",
  "#8b5cf6",
  "#ec4899",
  "#14b8a6",
  "#f97316",
];

// fondo de los gráficos
export const chartBackground = "#0b0b0b";

// fondo de la consola de registros, un poco más oscuro que el de la aplicación
export const consoleBackground = "#050505";

// texto sobre un botón de color
export const onAccent = "#fff";
