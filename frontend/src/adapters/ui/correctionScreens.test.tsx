import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { CorrectionPreviewDTO, CorrectionRuleSetDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { forgetInstrumentTypes } from "./instrumentTypes";
import { resetViewState } from "./viewState";
import { CorrectionsView } from "@/presentation/views/CorrectionsView";
import { CorrectionSection } from "@/presentation/components/samples/CorrectionSection";
import { SampleTable } from "@/presentation/components/samples/SampleTable";

// Las pantallas de la corrección de valores (fase 2): el editor de reglas, y en
// Muestras la marca de retenida y la asignación del punto de muestreo.
// LOS FACTORES SON INVENTADOS.

const api = {
  listCurrent: vi.fn<() => Promise<CorrectionRuleSetDTO[]>>(),
  get: vi.fn<(type: string) => Promise<CorrectionRuleSetDTO | null>>(),
  history: vi.fn<(type: string) => Promise<CorrectionRuleSetDTO[]>>(),
  save: vi.fn<(type: string, rules: CorrectionRuleSetDTO) => Promise<CorrectionRuleSetDTO>>(),
  preview: vi.fn<(type: string, rules: CorrectionRuleSetDTO) => Promise<CorrectionPreviewDTO>>(),
  assignSamplePoint: vi.fn<(uuid: string, pointId: string | null) => Promise<SampleOutputDTO>>(),
  listInstrumentTypes: vi.fn<() => Promise<InstrumentTypeOutputDTO[]>>(),
};

vi.mock("@/adapters/ui/services", () => ({
  corrections: {
    listCurrent: () => api.listCurrent(),
    get: (type: string) => api.get(type),
    history: (type: string) => api.history(type),
    save: (type: string, rules: CorrectionRuleSetDTO) => api.save(type, rules),
    preview: (type: string, rules: CorrectionRuleSetDTO) => api.preview(type, rules),
  },
  samples: { assignSamplePoint: (uuid: string, pointId: string | null) => api.assignSamplePoint(uuid, pointId) },
  plugins: { listInstrumentTypes: () => api.listInstrumentTypes() },
}));

const optiFuel: InstrumentTypeOutputDTO = {
  analyzerType: "OptiFuel",
  displayName: "PAC OptiFuel",
  visualization: "composition",
  primaryKeys: ["RON"],
  primaryLabel: "RON",
  primaryUnit: "",
  fields: {
    LimsID: { label: "ID de LIMS", unit: "", group: "Identificación" },
    RON: { label: "RON", unit: "", group: "Octanaje" },
    MON: { label: "MON", unit: "", group: "Octanaje" },
    Benzene: { label: "Benceno", unit: "%v", group: "Composición" },
  },
};

const rules: CorrectionRuleSetDTO = {
  analyzerType: "OptiFuel",
  enabled: true,
  samplePoint: {
    field: "sampleIdentifier",
    points: [
      { id: "PB11", names: ["PB11"] },
      { id: "TK112", names: ["TK112", "112"] },
    ],
    groups: {},
  },
  rules: [
    { analyte: "RON", points: ["PB11"], slope: 1.01, intercept: 0, decimals: 1 },
    { analyte: "RON", points: ["TK112"], slope: 0.99, intercept: 0, decimals: 1 },
  ],
  ignoreSampleIds: ["TestSampleID"],
  whenAnalyteHasNoRule: "hold",
  version: 1,
  savedAt: "2026-11-30T15:00:00Z",
};

const sample: SampleOutputDTO = {
  uuid: "u-1",
  serial: "23I-0256",
  analyzerType: "OptiFuel",
  sampleIdentifier: "PB1l",
  operator: "GIANI",
  program: "Gasoline",
  startAt: "2026-11-21T13:00:00Z",
  endAt: null,
  ibp: null,
  fbp: null,
  residue: null,
  recovery: null,
  fbpVolume: null,
  endOfTest: null,
  alarmBitmask: null,
  curve: [],
  extra: { RON: "89.0", MON: "83.4" },
  sourceIp: "192.168.1.17",
  receivedAt: "2026-11-21T13:00:05Z",
  warnings: [],
  units: {},
  correction: {
    status: "held",
    samplePoint: null,
    samplePointText: "PB1l",
    assignedByHand: false,
    ruleSetVersion: 1,
    reason: 'no se reconoce el punto de muestreo en "PB1l"',
    applied: [],
  },
};

const corrected: SampleOutputDTO = {
  ...sample,
  correction: {
    status: "corrected",
    samplePoint: "PB11",
    samplePointText: "PB1l",
    assignedByHand: true,
    ruleSetVersion: 1,
    reason: null,
    applied: [{ analyte: "RON", original: "89.0", corrected: "89.9", slope: 1.01, intercept: 0, decimals: 1 }],
  },
};

beforeEach(() => {
  resetViewState();
  forgetInstrumentTypes();
  for (const mock of Object.values(api)) mock.mockReset();
  api.listInstrumentTypes.mockResolvedValue([optiFuel]);
  api.listCurrent.mockResolvedValue([rules]);
  api.get.mockResolvedValue(rules);
  api.history.mockResolvedValue([rules]);
});

afterEach(cleanup);

describe("Muestras: la tabla", () => {
  const table = (items: SampleOutputDTO[]) =>
    render(<SampleTable items={items} selectedUuid={null} onSelect={() => undefined} sort={{ key: "received", descending: true }} onSort={() => undefined} />);

  it("una muestra corregida muestra el valor corregido, con su marca", async () => {
    table([corrected]);

    await waitFor(() => expect(screen.getByText(/89\.9/)).toBeTruthy());
    expect(screen.queryByText(/89\.0/)).toBeNull();
    expect(screen.getByText("Corregida")).toBeTruthy();
  });

  it("una retenida muestra el valor del equipo y dice que está retenida", async () => {
    table([sample]);

    await waitFor(() => expect(screen.getByText(/89\.0/)).toBeTruthy());
    expect(screen.getByText("Retenida").getAttribute("title")).toContain("PB1l");
  });

  it("una muestra sin corrección no lleva marca", async () => {
    table([{ ...sample, correction: null }]);

    await waitFor(() => expect(screen.getByText(/89\.0/)).toBeTruthy());
    expect(screen.queryByText("Retenida")).toBeNull();
    expect(screen.queryByText("Corregida")).toBeNull();
  });
});

describe("Muestras: el detalle de una retenida", () => {
  it("dice por qué no se exportó y deja asignarle el punto", async () => {
    const onReviewed = vi.fn();
    api.assignSamplePoint.mockResolvedValue(corrected);
    render(<CorrectionSection sample={sample} onReviewed={onReviewed} />);

    expect((screen.getByRole("alert")).textContent).toContain('No se exportó: no se reconoce el punto de muestreo en "PB1l"');
    // los puntos salen de las reglas de ese tipo de equipo
    const select = await screen.findByLabelText("Asignar el punto de muestreo");
    await waitFor(() => expect(within(select).getByRole("option", { name: "PB11" })).toBeTruthy());
    const assign = screen.getByRole("button", { name: "Asignar y exportar" });
    expect(((assign) as HTMLButtonElement).disabled).toBe(true);

    fireEvent.change(select, { target: { value: "PB11" } });
    fireEvent.click(assign);

    await waitFor(() => expect(onReviewed).toHaveBeenCalledWith(corrected));
    expect(api.assignSamplePoint).toHaveBeenCalledWith("u-1", "PB11");
  });

  it("si el backend no la puede corregir, muestra el motivo y la muestra sigue retenida", async () => {
    const onReviewed = vi.fn();
    api.assignSamplePoint.mockRejectedValue(new Error('el punto de muestreo "PB11" no existe en las reglas'));
    render(<CorrectionSection sample={sample} onReviewed={onReviewed} />);
    const select = await screen.findByLabelText("Asignar el punto de muestreo");
    await waitFor(() => expect(within(select).getByRole("option", { name: "PB11" })).toBeTruthy());

    fireEvent.change(select, { target: { value: "PB11" } });
    fireEvent.click(screen.getByRole("button", { name: "Asignar y exportar" }));

    await waitFor(() => expect(screen.getByText(/no existe en las reglas/)).toBeTruthy());
    expect(onReviewed).not.toHaveBeenCalled();
  });

  it('"volver a evaluar" la pasa de nuevo por las reglas, sin asignarle nada', async () => {
    const onReviewed = vi.fn();
    api.assignSamplePoint.mockResolvedValue(sample);
    render(<CorrectionSection sample={sample} onReviewed={onReviewed} />);
    await screen.findByLabelText("Asignar el punto de muestreo");

    fireEvent.click(screen.getByRole("button", { name: "volver a evaluar" }));

    await waitFor(() => expect(api.assignSamplePoint).toHaveBeenCalledWith("u-1", null));
  });

  it("una corregida muestra el valor del equipo, la regla y el corregido; no deja cambiarle el punto", () => {
    render(<CorrectionSection sample={corrected} onReviewed={() => undefined} />);

    const row = screen.getByText("RON").closest("tr")!;
    expect((row).textContent).toContain("89.0");
    expect((row).textContent).toContain("× 1.01");
    expect((row).textContent).toContain("89.9");
    expect(screen.getByText("PB11 (asignado a mano)")).toBeTruthy();
    expect(screen.queryByLabelText("Asignar el punto de muestreo")).toBeNull();
  });

  it("una muestra sin corrección no muestra la sección", () => {
    const { container } = render(<CorrectionSection sample={{ ...sample, correction: null }} onReviewed={() => undefined} />);
    expect(container.innerHTML).toBe("");
  });
});

describe("Correcciones: el editor de reglas", () => {
  const open = async () => {
    render(<CorrectionsView />);
    return await screen.findByLabelText("Factor de RON en PB11");
  };

  it("carga las reglas vigentes en la grilla", async () => {
    const factor = await open();

    expect(((factor) as HTMLInputElement).value).toBe("1.01");
    expect(((screen.getByLabelText("Factor de RON en TK112")) as HTMLInputElement).value).toBe("0.99");
    expect(((screen.getByLabelText("Formas de escribir el punto TK112")) as HTMLInputElement).value).toBe("TK112, 112");
    expect((screen.getByRole("status")).textContent).toContain("Versión 1");
    expect(((screen.getByRole("button", { name: "Guardar reglas" })) as HTMLButtonElement).disabled).toBe(true);
  });

  it("guarda lo que se cambió, como una versión nueva", async () => {
    const factor = await open();
    api.save.mockImplementation(async (_type, sent) => ({ ...sent, version: 2, savedAt: "2026-11-30T16:00:00Z" }));
    api.history.mockResolvedValue([{ ...rules, version: 2 }, rules]);

    fireEvent.change(factor, { target: { value: "1,02" } });
    expect((screen.getByRole("status")).textContent).toContain("Cambios sin guardar");
    fireEvent.click(screen.getByRole("button", { name: "Guardar reglas" }));

    await waitFor(() => expect((screen.getByRole("status")).textContent).toContain("Guardado como versión 2"));
    const [type, sent] = api.save.mock.calls[0];
    expect(type).toBe("OptiFuel");
    expect(sent.rules).toEqual([
      { analyte: "RON", points: ["PB11"], slope: 1.02, intercept: 0, decimals: 1 },
      { analyte: "RON", points: ["TK112"], slope: 0.99, intercept: 0, decimals: 1 },
    ]);
    expect(((screen.getByRole("button", { name: "Guardar reglas" })) as HTMLButtonElement).disabled).toBe(true);
  });

  it("con una casilla mal escrita no manda nada al backend y dice cuál es", async () => {
    const factor = await open();

    fireEvent.change(factor, { target: { value: "uno coma cero" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar reglas" }));

    expect((await screen.findByRole("alert")).textContent).toContain('RON en PB11: el factor "uno coma cero" no es un número');
    expect(api.save).not.toHaveBeenCalled();
  });

  it("si el backend rechaza las reglas, muestra cada motivo y lo editado no se pierde", async () => {
    const factor = await open();
    api.save.mockRejectedValue(new Error('el nombre "112" figura en dos puntos: PB11 y TK112; RON tiene dos reglas para el punto PB11'));

    fireEvent.change(factor, { target: { value: "1.5" } });
    fireEvent.click(screen.getByRole("button", { name: "Guardar reglas" }));

    const alert = await screen.findByRole("alert");
    expect(within(alert).getAllByRole("listitem")).toHaveLength(2);
    expect(((screen.getByLabelText("Factor de RON en PB11")) as HTMLInputElement).value).toBe("1.5");
  });

  it("solo ofrece agregar analitos que el equipo tiene y que no están ya en la grilla", async () => {
    await open();

    const options = within(screen.getByLabelText("Analito para agregar")).getAllByRole("option").map((o) => o.textContent);

    expect(options).toEqual(["Elegir un analito…", "MON", "Benzene — Benceno"]);
  });

  it("la vista previa manda las reglas que se están editando, sin guardarlas", async () => {
    const factor = await open();
    api.preview.mockResolvedValue({
      problems: [],
      samples: [
        { uuid: "u-1", sampleIdentifier: "PB1l", receivedAt: sample.receivedAt, result: sample.correction! },
        { uuid: "u-2", sampleIdentifier: "pb-11", receivedAt: sample.receivedAt, result: corrected.correction! },
      ],
    });

    fireEvent.change(factor, { target: { value: "1.03" } });
    fireEvent.click(screen.getByRole("button", { name: "Probar con las últimas muestras" }));

    await waitFor(() => expect(screen.getByText("2 muestras · 1 quedarían retenidas")).toBeTruthy());
    expect(api.preview.mock.calls[0][1].rules[0].slope).toBe(1.03);
    expect(api.save).not.toHaveBeenCalled();
    expect(screen.getByText("RON 89.0 → 89.9")).toBeTruthy();
  });

  it("un tipo de equipo sin reglas arranca con la grilla vacía y apagado", async () => {
    api.listCurrent.mockResolvedValue([]);
    api.get.mockResolvedValue(null);
    api.history.mockResolvedValue([]);
    render(<CorrectionsView />);

    expect(await screen.findByText("Todavía no hay puntos de muestreo.")).toBeTruthy();
    expect((screen.getByRole("status")).textContent).toContain("Sin reglas guardadas");
    expect((screen.getByRole("switch")).getAttribute("aria-checked")).toBe("false");
    expect(screen.getByText("Este tipo de equipo todavía no tiene reglas guardadas.")).toBeTruthy();
  });
});
