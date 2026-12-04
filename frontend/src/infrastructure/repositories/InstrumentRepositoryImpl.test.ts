import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/infrastructure/api/httpClient";
import { InstrumentRepositoryImpl } from "./InstrumentRepositoryImpl";

// Guardar la salida de un equipo: el backend puede guardarla sin más, guardarla con un
// aviso sobre la carpeta, o no aceptarla. Las tres son respuestas; lo demás es un error.

const request = vi.fn();
vi.mock("@/infrastructure/api/httpClient", async (original) => ({
  ...(await original<typeof import("@/infrastructure/api/httpClient")>()),
  request: (...args: unknown[]) => request(...args),
}));

describe("guardar la salida de un equipo", () => {
  const repo = new InstrumentRepositoryImpl();
  const change = { hotFolderFormat: "lims_ethernet" as const, hotFolderDir: "/export/LB_706", alias: null };

  // con llaves: lo que devuelve beforeEach se ejecuta como limpieza al terminar el test,
  // y mockReset() devuelve el propio simulador
  beforeEach(() => {
    request.mockReset();
  });

  it("guardada sin avisos: el backend contesta sin cuerpo", async () => {
    request.mockResolvedValue(undefined);

    expect(await repo.setRoute("15003", change)).toEqual({ saved: true, warnings: [] });
    expect(request).toHaveBeenCalledWith("PATCH", "/api/instruments/15003/route", {
      hotFolderFormat: "lims_ethernet",
      hotFolderDir: "/export/LB_706",
      alias: "",
    });
  });

  it("guardada con un aviso sobre la carpeta", async () => {
    request.mockResolvedValue({ warnings: ['La carpeta "/export/LB_70" no existía.'] });

    expect(await repo.setRoute("15003", { ...change, hotFolderDir: "/export/LB_70" })).toEqual({
      saved: true,
      warnings: ['La carpeta "/export/LB_70" no existía.'],
    });
  });

  it("no aceptada: devuelve los motivos, no lanza un error", async () => {
    const reason = '"C:\\lims" es una carpeta de Windows, y el programa corre dentro de Docker.';
    request.mockRejectedValue(new ApiError(400, "PATCH", "/api/instruments/15003/route", [reason]));

    expect(await repo.setRoute("15003", { ...change, hotFolderDir: "C:\\lims" })).toEqual({ saved: false, reasons: [reason] });
  });

  it("sin conexión, o con una falla del backend, sí es un error", async () => {
    request.mockRejectedValue(new ApiError(0, "PATCH", "/api/instruments/15003/route", []));
    await expect(repo.setRoute("15003", change)).rejects.toBeInstanceOf(ApiError);

    request.mockRejectedValue(new ApiError(500, "PATCH", "/api/instruments/15003/route", ["error interno"]));
    await expect(repo.setRoute("15003", change)).rejects.toBeInstanceOf(ApiError);
  });
});
