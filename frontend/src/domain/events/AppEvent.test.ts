import { describe, it, expect } from "vitest";
import contract from "./events.contract.json";
import { APP_EVENT_TYPES, parseAppEvent } from "./AppEvent";

// events.contract.json son ejemplos de cada aviso tal como los manda el backend.
// Un test del backend (EventContractTests) comprueba que los manda así; este
// comprueba que el frontend los entiende. Si un lado cambia un nombre, falla.
describe("contrato de avisos en vivo", () => {
  it("el frontend entiende cada ejemplo que manda el backend", () => {
    expect(contract.length).toBeGreaterThan(0);
    for (const example of contract) {
      expect(parseAppEvent(example), JSON.stringify(example)).not.toBeNull();
    }
  });

  it("el contrato tiene al menos un ejemplo de cada tipo de aviso que el frontend conoce", () => {
    const typesInContract = new Set(contract.map((e) => e.type));
    for (const type of APP_EVENT_TYPES) {
      expect(typesInContract.has(type), `falta un ejemplo de ${type}`).toBe(true);
    }
  });

  it("el contrato no trae tipos que el frontend no conoce", () => {
    for (const example of contract) {
      expect(APP_EVENT_TYPES).toContain(example.type);
    }
  });
});

describe("parseAppEvent", () => {
  it("descarta lo que no es un aviso conocido", () => {
    expect(parseAppEvent(null)).toBeNull();
    expect(parseAppEvent("texto")).toBeNull();
    expect(parseAppEvent({ type: "SampleReceived", payload: {} })).toBeNull();
    expect(parseAppEvent({ type: "sample_received" })).toBeNull();
  });

  it("descarta un aviso al que le falta un campo", () => {
    expect(parseAppEvent({ type: "sample_received", data: { uuid: "u", serial: "1" } })).toBeNull();
  });

  it("acepta un campo que viene en null", () => {
    const e = parseAppEvent({ type: "instrument_discovered", data: { serial: "1", analyzerType: "OptiPMD", ip: null } });
    expect(e?.type).toBe("instrument_discovered");
  });
});
