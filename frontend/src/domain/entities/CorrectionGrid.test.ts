import { describe, expect, it } from "vitest";
import { Correction } from "./Correction";
import { CorrectionGrid, parseNumber } from "./CorrectionGrid";
import type { CorrectionRuleSetDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";

// La grilla del editor de reglas de corrección, y la muestra "como se informa".
// LOS FACTORES SON INVENTADOS: lo que se prueba es el mecanismo.

const saved: CorrectionRuleSetDTO = {
  analyzerType: "OptiFuel",
  enabled: true,
  samplePoint: {
    field: "sampleIdentifier",
    points: [
      { id: "PB11", names: ["PB11"] },
      { id: "TK109", names: ["TK109", "109"] },
      { id: "TK112", names: ["TK112", "112"] },
    ],
    groups: { TANQUES: ["TK109", "TK112"] },
  },
  rules: [
    { analyte: "RON", points: ["PB11"], slope: 1.01, intercept: 0, decimals: 1 },
    { analyte: "RON", points: ["@tanques"], slope: 0.99, intercept: 0, decimals: 1 },
    { analyte: "MON", points: ["@TANQUES"], slope: 1.02, intercept: -0.5, decimals: null },
  ],
  ignoreSampleIds: ["TestSampleID"],
  whenAnalyteHasNoRule: "hold",
  version: 3,
  savedAt: "2026-11-30T15:00:00Z",
};

describe("de las reglas guardadas a la grilla", () => {
  const draft = CorrectionGrid.fromRuleSet(saved);
  const row = (analyte: string) => draft.rows.find((r) => r.analyte === analyte)!;
  const key = (id: string) => draft.points.find((p) => p.id === id)!.key;

  it("hay una fila por analito y una columna por punto", () => {
    expect(draft.rows.map((r) => r.analyte)).toEqual(["RON", "MON"]);
    expect(draft.points.map((p) => p.id)).toEqual(["PB11", "TK109", "TK112"]);
    expect(draft.points[1].names).toBe("TK109, 109");
  });

  it("un grupo se abre: cada punto del grupo queda con su casilla", () => {
    expect(CorrectionGrid.cell(row("RON"), key("PB11")).slope).toBe("1.01");
    expect(CorrectionGrid.cell(row("RON"), key("TK109")).slope).toBe("0.99");
    expect(CorrectionGrid.cell(row("RON"), key("TK112")).slope).toBe("0.99");
  });

  it("una casilla sin regla queda vacía", () => {
    expect(CorrectionGrid.cell(row("MON"), key("PB11"))).toEqual({ slope: "", intercept: "" });
    expect(CorrectionGrid.cell(row("MON"), key("TK112"))).toEqual({ slope: "1.02", intercept: "-0.5" });
  });

  it("los decimales van por fila; vacío = los del valor del equipo", () => {
    expect(row("RON").decimals).toBe("1");
    expect(row("MON").decimals).toBe("");
  });
});

describe("de la grilla a las reglas", () => {
  it("ida y vuelta dan las mismas reglas, sin grupos", () => {
    const back = CorrectionGrid.toRuleSet(CorrectionGrid.fromRuleSet(saved));

    expect(back.rules).toEqual([
      { analyte: "RON", points: ["PB11"], slope: 1.01, intercept: 0, decimals: 1 },
      { analyte: "RON", points: ["TK109", "TK112"], slope: 0.99, intercept: 0, decimals: 1 },
      { analyte: "MON", points: ["TK109", "TK112"], slope: 1.02, intercept: -0.5, decimals: null },
    ]);
    expect(back.samplePoint.groups).toEqual({});
    expect(back.samplePoint.points).toEqual(saved.samplePoint.points);
    expect(back.ignoreSampleIds).toEqual(["TestSampleID"]);
    expect(back.enabled).toBe(true);
  });

  it("acepta coma decimal, y una casilla vacía no genera regla", () => {
    let draft = CorrectionGrid.addPoint(CorrectionGrid.empty("OptiFuel"));
    const point = draft.points[0].key;
    draft = CorrectionGrid.setPoint(draft, point, { id: " PB11 ", names: "PB11, pb once" });
    draft = CorrectionGrid.addRow(CorrectionGrid.addRow(draft, "RON"), "MON");
    draft = CorrectionGrid.setCell(draft, "RON", point, { slope: "1,015", intercept: "0,2" });

    expect(CorrectionGrid.problems(draft)).toEqual([]);
    const rules = CorrectionGrid.toRuleSet(draft);
    expect(rules.rules).toEqual([{ analyte: "RON", points: ["PB11"], slope: 1.015, intercept: 0.2, decimals: null }]);
    expect(rules.samplePoint.points).toEqual([{ id: "PB11", names: ["PB11", "pb once"] }]);
  });
});

describe("editar la grilla", () => {
  it("cambiarle el nombre a un punto no mueve ni pisa sus casillas", () => {
    let draft = CorrectionGrid.fromRuleSet(saved);
    const pb11 = draft.points[0].key;
    // mientras se escribe, el nombre pasa por el de otro punto
    draft = CorrectionGrid.setPoint(draft, pb11, { id: "TK109" });
    draft = CorrectionGrid.setPoint(draft, pb11, { id: "TK1090" });

    const ron = draft.rows[0];
    expect(CorrectionGrid.cell(ron, pb11).slope).toBe("1.01");
    expect(CorrectionGrid.cell(ron, draft.points[1].key).slope).toBe("0.99");
  });

  it("quitar un punto se lleva sus casillas y nada más", () => {
    let draft = CorrectionGrid.fromRuleSet(saved);
    draft = CorrectionGrid.removePoint(draft, draft.points[0].key);

    expect(draft.points.map((p) => p.id)).toEqual(["TK109", "TK112"]);
    expect(CorrectionGrid.toRuleSet(draft).rules.map((r) => `${r.analyte} ${r.points.join("+")}`)).toEqual([
      "RON TK109+TK112",
      "MON TK109+TK112",
    ]);
  });

  it("igualar la fila copia una casilla a todos los puntos", () => {
    let draft = CorrectionGrid.fromRuleSet(saved);
    draft = CorrectionGrid.fillRow(draft, "RON", draft.points[0].key);

    expect(CorrectionGrid.toRuleSet(draft).rules[0]).toEqual({
      analyte: "RON",
      points: ["PB11", "TK109", "TK112"],
      slope: 1.01,
      intercept: 0,
      decimals: 1,
    });
  });

  it("no cambia el borrador que recibe", () => {
    const draft = CorrectionGrid.fromRuleSet(saved);
    const before = JSON.stringify(draft);

    CorrectionGrid.setCell(draft, "RON", draft.points[0].key, { slope: "2" });
    CorrectionGrid.removeRow(draft, "MON");
    CorrectionGrid.addPoint(draft);

    expect(JSON.stringify(draft)).toBe(before);
  });

  it("no agrega dos veces el mismo analito", () => {
    const draft = CorrectionGrid.addRow(CorrectionGrid.fromRuleSet(saved), "RON");
    expect(draft.rows.filter((r) => r.analyte === "RON")).toHaveLength(1);
  });
});

describe("lo que impide guardar", () => {
  it("dice qué casilla está mal", () => {
    let draft = CorrectionGrid.fromRuleSet(saved);
    const [pb11, tk109, tk112] = draft.points.map((p) => p.key);
    draft = CorrectionGrid.setCell(draft, "RON", pb11, { slope: "uno" });
    draft = CorrectionGrid.setCell(draft, "RON", tk109, { slope: "0" });
    draft = CorrectionGrid.setCell(draft, "MON", pb11, { slope: "", intercept: "0.5" });
    draft = CorrectionGrid.setCell(draft, "MON", tk112, { intercept: "x" });
    draft = CorrectionGrid.setRowDecimals(draft, "RON", "1.5");

    const problems = CorrectionGrid.problems(draft).join(" | ");

    expect(problems).toContain('RON en PB11: el factor "uno" no es un número');
    expect(problems).toContain("RON en TK109: el factor no puede ser 0");
    expect(problems).toContain("MON en PB11: falta el factor");
    expect(problems).toContain('MON en TK112: lo que se suma, "x", no es un número');
    expect(problems).toContain("RON: los decimales tienen que ser un número entero de 0 a 10");
  });

  it("un punto sin nombre, repetido o sin forma de escribirse", () => {
    let draft = CorrectionGrid.fromRuleSet(saved);
    draft = CorrectionGrid.addPoint(draft);
    draft = CorrectionGrid.setPoint(draft, draft.points[1].key, { id: "pb11" });
    draft = CorrectionGrid.setPoint(draft, draft.points[2].key, { names: " , " });

    const problems = CorrectionGrid.problems(draft).join(" | ");

    expect(problems).toContain("Hay un punto de muestreo sin identificador");
    expect(problems).toContain("El punto de muestreo pb11 está repetido");
    expect(problems).toContain("El punto TK112 no tiene ninguna forma de escribirse");
  });

  it("unas reglas bien cargadas no tienen problemas", () => {
    expect(CorrectionGrid.problems(CorrectionGrid.fromRuleSet(saved))).toEqual([]);
  });
});

describe("leer un número escrito por una persona", () => {
  it.each([
    ["1.01", 1.01],
    ["1,01", 1.01],
    [" -0,5 ", -0.5],
    ["2", 2],
    [".5", 0.5],
  ])("%s", (text, expected) => expect(parseNumber(text)).toBe(expected));

  it.each(["", "uno", "1.2.3", "1e3", "0x10", "-"])("%s no es un número", (text) => expect(parseNumber(text)).toBeNull());
});

describe("la muestra como se informa", () => {
  const sample: SampleOutputDTO = {
    uuid: "u-1",
    serial: "23I-0256",
    analyzerType: "OptiFuel",
    sampleIdentifier: "tk 112 alc",
    operator: null,
    program: null,
    startAt: null,
    endAt: null,
    ibp: 31,
    fbp: 178,
    residue: null,
    recovery: null,
    fbpVolume: null,
    endOfTest: null,
    alarmBitmask: null,
    curve: [],
    extra: { RON: "89.0", MON: "83.4", Density: "654.9", IBP: "31" },
    sourceIp: null,
    receivedAt: "2026-11-30T15:00:00Z",
    warnings: [],
    units: {},
    correction: {
      status: "corrected",
      samplePoint: "TK112",
      samplePointText: "tk 112 alc",
      assignedByHand: false,
      ruleSetVersion: 1,
      reason: null,
      applied: [
        { analyte: "RON", original: "89.0", corrected: "88.1", slope: 0.99, intercept: 0, decimals: 1 },
        { analyte: "MON", original: "83.4", corrected: "84.6", slope: 1.02, intercept: -0.5, decimals: 1 },
        { analyte: "IBP", original: "31", corrected: "33", slope: 1, intercept: 2, decimals: 0 },
      ],
    },
  };

  it("lleva los valores corregidos, y lo demás como llegó", () => {
    const reported = Correction.reported(sample);

    expect(reported.extra).toEqual({ RON: "88.1", MON: "84.6", Density: "654.9", IBP: "33" });
    expect(reported.ibp).toBe(33);
    expect(reported.fbp).toBe(178);
  });

  it("no toca la muestra: los valores del equipo siguen ahí", () => {
    Correction.reported(sample);
    expect(sample.extra.RON).toBe("89.0");
    expect(sample.ibp).toBe(31);
  });

  it("una retenida, o una sin corrección, se muestra con los valores del equipo", () => {
    const held = { ...sample, correction: { ...sample.correction!, status: "held" as const, applied: [], reason: "no se reconoce" } };
    const plain = { ...sample, correction: null };

    expect(Correction.reported(held)).toBe(held);
    expect(Correction.reported(plain)).toBe(plain);
    expect(Correction.isHeld(held)).toBe(true);
    expect(Correction.isHeld(sample)).toBe(false);
  });

  it("la regla se escribe como una cuenta", () => {
    const [ron, mon, ibp] = sample.correction!.applied;
    expect(Correction.ruleText(ron)).toBe("× 0.99");
    expect(Correction.ruleText(mon)).toBe("× 1.02 − 0.5");
    expect(Correction.ruleText(ibp)).toBe("× 1 + 2");
    expect(Correction.summary(sample.correction!)).toBe("RON 89.0 → 88.1 · MON 83.4 → 84.6 · IBP 31 → 33");
  });
});
