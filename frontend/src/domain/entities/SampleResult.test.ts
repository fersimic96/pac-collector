import { describe, it, expect } from "vitest";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { primaryResultText, primaryValue, resultKeys, resultRows } from "./SampleResult";

const sample = (over: Partial<SampleOutputDTO>): SampleOutputDTO => ({
  uuid: "u",
  serial: "1",
  analyzerType: "X",
  sampleIdentifier: "m",
  operator: null,
  program: null,
  startAt: null,
  endAt: null,
  ibp: null,
  fbp: null,
  residue: null,
  recovery: null,
  fbpVolume: null,
  endOfTest: null,
  alarmBitmask: null,
  curve: [],
  extra: {},
  sourceIp: null,
  receivedAt: "2026-11-20T13:00:00Z",
  warnings: [],
  units: {},
  ...over,
});

// lo que entrega el backend para un equipo de un solo valor
const cloud: InstrumentTypeOutputDTO = {
  analyzerType: "OptiCPP",
  displayName: "PAC OptiCPP",
  visualization: "scalar",
  primaryKeys: ["CloudpointResult", "Cloud_Result", "CloudPoint"],
  primaryLabel: "Cloud Point",
  primaryUnit: "°C",
  fields: {
    CloudpointResult: { label: "Cloud Point", unit: "°C", group: "Resultado" },
    Cloud_ResultTime: { label: "Tiempo de resultado", unit: "s", group: "Resultado" },
    OperatorId: { label: "Operador", unit: "", group: "Identificación" },
  },
};

const distillation: InstrumentTypeOutputDTO = {
  analyzerType: "OptiPMD",
  displayName: "PAC OptiPMD",
  visualization: "distillation",
  primaryKeys: [],
  primaryLabel: "",
  primaryUnit: "",
  fields: {},
};

describe("resultado principal de una muestra", () => {
  it("toma el campo que diga el backend, sea cual sea el equipo", () => {
    const s = sample({ extra: { CloudpointResult: "-5.7" } });
    expect(primaryResultText(s, cloud)).toBe("Cloud Point -5.7 °C");
    expect(primaryValue(s, cloud)?.value).toBe(-5.7);
  });

  it("encuentra el dato aunque llegue con el nombre que usa la impresión", () => {
    // por red el campo se llama CloudpointResult y por impresión CloudPoint:
    // antes cada pantalla buscaba uno distinto y la otra mostraba un guion
    const s = sample({ extra: { CloudPoint: "-6.0" } });
    expect(primaryResultText(s, cloud)).toBe("Cloud Point -6.0 °C");
  });

  it("en destilación muestra IBP y FBP", () => {
    expect(primaryResultText(sample({ ibp: 142.7, fbp: 366.9 }), distillation)).toBe("IBP 142.7 / FBP 366.9 °C");
    expect(primaryResultText(sample({ ibp: 142.7 }), distillation)).toBe("IBP 142.7 °C");
  });

  it("sin dato, o sin descripción del tipo, muestra un guion", () => {
    expect(primaryResultText(sample({}), cloud)).toBe("—");
    expect(primaryResultText(sample({ extra: { CloudpointResult: "1" } }), undefined)).toBe("—");
  });

  it("un valor que no es número se muestra igual, sin valor numérico", () => {
    const s = sample({ extra: { CloudpointResult: "N/D" } });
    expect(primaryResultText(s, cloud)).toBe("Cloud Point N/D °C");
    expect(primaryValue(s, cloud)?.value).toBeNull();
  });
});

describe("filas de resultados del detalle", () => {
  it("lista el principal y los demás campos del grupo Resultado, con etiqueta y unidad", () => {
    const s = sample({ extra: { CloudpointResult: "-5.7", Cloud_ResultTime: "120", OperatorId: "ANA" } });
    expect(resultRows(s, cloud)).toEqual([
      ["Cloud Point", "-5.7 °C"],
      ["Tiempo de resultado", "120 s"],
    ]);
    expect([...resultKeys(s, cloud)].sort()).toEqual(["Cloud_ResultTime", "CloudpointResult"]);
  });

  it("en destilación lista los valores propios de la muestra", () => {
    expect(resultRows(sample({ ibp: 142.7, fbp: 366.9, residue: 1.2 }), distillation)).toEqual([
      ["IBP", "142.7 °C"],
      ["FBP", "366.9 °C"],
      ["Residuo", "1.2 %"],
    ]);
  });
});
