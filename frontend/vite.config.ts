import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import path from "path";

// En desarrollo (pnpm dev) la pantalla corre en el puerto 1420 y Vite le pasa
// al backend todo lo que empiece con /api. La dirección del backend se puede
// cambiar con la variable PAC_API_URL.
const apiUrl = process.env.PAC_API_URL ?? "http://127.0.0.1:5174";

export default defineConfig({
  plugins: [react()],

  resolve: {
    alias: {
      "@": path.resolve(__dirname, "./src"),
    },
  },

  clearScreen: false,

  server: {
    port: 1420,
    strictPort: true,
    proxy: {
      // la conexión de avisos en vivo (más específica, va primero)
      "/api/events": {
        target: apiUrl.replace(/^http/, "ws"),
        ws: true,
        rewriteWsOrigin: true,
      },
      // el resto de la API
      "/api": {
        target: apiUrl,
        changeOrigin: true,
        // el backend rechaza los pedidos que vienen de otra página (encabezado
        // Origin distinto del suyo). En desarrollo la pantalla sale de otro puerto,
        // así que el proxy quita ese encabezado: para el backend es un pedido propio.
        configure: (proxy) => {
          proxy.on("proxyReq", (proxyReq) => proxyReq.removeHeader("origin"));
        },
      },
    },
  },
});
