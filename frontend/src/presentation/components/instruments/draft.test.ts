import { describe, expect, it } from "vitest";
import { EMPTY_DRAFT, inputOf } from "./draft";

// "Confirmarle al equipo cada resultado guardado": lo que se manda al backend
describe("formulario de equipos: confirmar los resultados", () => {
  const poll = { ...EMPTY_DRAFT, serial: "100164", analyzerType: "OptiFlash", connection: "poll" as const };

  it("viene apagado en un equipo nuevo", () => {
    expect(EMPTY_DRAFT.pollAckResults).toBe(false);
    expect(inputOf(poll).pollAckResults).toBe(false);
  });

  it("se manda encendido cuando también se leen los resultados", () => {
    expect(inputOf({ ...poll, pollReadResults: true, pollAckResults: true }).pollAckResults).toBe(true);
  });

  it("sin leer resultados no hay nada que confirmar: se manda apagado", () => {
    expect(inputOf({ ...poll, pollReadResults: false, pollAckResults: true }).pollAckResults).toBe(false);
  });

  it("en un equipo que no es por consulta no se manda", () => {
    const input = inputOf({ ...poll, connection: "lims_ethernet", pollReadResults: true, pollAckResults: true });
    expect(input.pollAckResults).toBeUndefined();
    expect(input.pollReadResults).toBeUndefined();
  });
});
