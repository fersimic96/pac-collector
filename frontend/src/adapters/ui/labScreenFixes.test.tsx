import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { ActivityEntryDTO, PollDeviceStatusDTO } from "@/domain/outputDTO/ServerOutputDTO";
import { formatDate, formatDateTime, formatTime } from "./dates";
import { addressText, instrumentState } from "./instrumentState";
import { MAX_LINES, mergeActivity, visibleActivity } from "./activityLog";
import { resetViewState } from "./viewState";
import { InstrumentStateBadge } from "@/presentation/components/common/InstrumentStateBadge";

// Arreglos de pantallas e indicadores que salieron de la prueba con equipos
// reales del 27/11/2026 (sección B de Planificaciones.md).

const listActivity = vi.fn<(afterId: number) => Promise<ActivityEntryDTO[]>>();
vi.mock("@/adapters/ui/services", () => ({
  server: { listActivity: (afterId: number) => listActivity(afterId) },
}));

const sends: InstrumentOutputDTO = {
  serial: "23I-0256",
  analyzerType: "OptiFuel",
  alias: null,
  lastIp: "192.168.1.17",
  firmware: null,
  firstSeenAt: "2026-11-27T19:00:00Z",
  lastSeenAt: "2026-11-27T19:00:00Z",
  totalSamples: 1,
  enabled: true,
  connection: "lims_ethernet",
  notes: null,
  pollPort: 8825,
  pollIntervalMs: 1000,
  pollReadResults: false,
  pollAckResults: false,
  online: false,
  addressUnavailable: false,
  waitingForFolder: 0,
};

const polled: InstrumentOutputDTO = { ...sends, serial: "15003", analyzerType: "OptiDist", connection: "poll", lastIp: "192.168.1.113" };

const answering: PollDeviceStatusDTO = {
  serial: "15003",
  ip: "192.168.1.113",
  connected: true,
  lastError: null,
  lastSeenAt: "2026-11-27T19:00:00Z",
  statusText: "Idle",
  pendingResult: false,
  lastSampleId: null,
  lastResultAt: null,
};

describe("B7: la hora, siempre en 24 horas", () => {
  it("las 14:50 se escriben 14:50, no 02:50", () => {
    expect(formatDateTime(new Date(2026, 10, 29, 14, 50, 0))).toBe("29/11/2026, 14:50:00");
    expect(formatTime(new Date(2026, 10, 29, 14, 50, 7))).toBe("14:50:07");
  });

  it("la medianoche es 00, no 24 ni 12", () => {
    expect(formatDateTime(new Date(2026, 10, 29, 0, 5, 0))).toBe("29/11/2026, 00:05:00");
  });

  it("acepta la fecha como texto, y sin fecha escribe una raya", () => {
    expect(formatDateTime(new Date(2026, 10, 29, 9, 3, 0).toISOString())).toBe("29/11/2026, 09:03:00");
    expect(formatDateTime(null)).toBe("—");
    expect(formatDateTime("no es una fecha")).toBe("—");
    expect(formatDate(new Date(2026, 0, 5))).toBe("05/01/2026");
  });
});

describe("B1 y B3: el estado de un equipo", () => {
  it("un equipo que envía: en línea o sin señal, según el backend", () => {
    expect(instrumentState({ ...sends, online: true }, undefined, false).label).toBe("en línea");
    expect(instrumentState(sends, undefined, false).label).toBe("sin señal");
  });

  it("un equipo en consulta que contesta figura conectado", () => {
    const state = instrumentState({ ...polled, online: true }, answering, true);
    expect(state.label).toBe("conectado");
    expect(state.tone).toBe("on");
    expect(state.readingOff).toBe(false);
  });

  it("B3: con un resultado esperando y la lectura apagada, lo dice", () => {
    const state = instrumentState(polled, { ...answering, pendingResult: true }, true);
    expect(state.label).toBe("resultado pendiente — lectura apagada");
    expect(state.tone).toBe("warn");
    expect(state.readingOff).toBe(true);
  });

  it("con la lectura encendida es solo un resultado pendiente", () => {
    const state = instrumentState({ ...polled, pollReadResults: true }, { ...answering, pendingResult: true }, true);
    expect(state.label).toBe("resultado pendiente");
    expect(state.readingOff).toBe(false);
  });

  it("si no se pudo conectar, el motivo queda a mano", () => {
    const state = instrumentState(polled, { ...answering, connected: false, lastError: "Connection refused" }, true);
    expect(state.label).toBe("sin conexión");
    expect(state.tone).toBe("error");
    expect(state.hint).toBe("Connection refused");
  });

  it("con la consulta detenida no dice 'conectando' para siempre", () => {
    expect(instrumentState(polled, { ...answering, connected: false }, false).label).toBe("consulta detenida");
  });

  it("un equipo deshabilitado figura deshabilitado, conteste o no", () => {
    expect(instrumentState({ ...polled, enabled: false }, answering, true).label).toBe("deshabilitado");
  });

  it("la insignia muestra el texto y deja la explicación al pasar el mouse", () => {
    render(<InstrumentStateBadge state={instrumentState(polled, { ...answering, pendingResult: true }, true)} />);
    const badge = screen.getByText("resultado pendiente — lectura apagada");
    expect(badge.getAttribute("title")).toContain("Leer los resultados");
    cleanup();
  });
});

describe("B6: la dirección interna de Docker", () => {
  const hidden: InstrumentOutputDTO = { ...sends, lastIp: null, addressUnavailable: true };

  it("no se muestra como la dirección del equipo", () => {
    expect(addressText(hidden).text).toBe("no disponible");
    expect(addressText(hidden).hint).toContain("Docker Desktop");
  });

  it("una dirección real se muestra tal cual, y una sin cargar es una raya", () => {
    expect(addressText(sends)).toEqual({ text: "192.168.1.17", hint: null });
    expect(addressText({ ...sends, lastIp: null }).text).toBe("—");
  });

  it("'sin señal' explica que en Docker solo se sabe del equipo cuando manda algo", () => {
    expect(instrumentState(hidden, undefined, false).hint).toContain("solo se sabe cuando manda un resultado");
    expect(instrumentState(sends, undefined, false).hint).toBeNull();
  });
});

const line = (id: number, level: ActivityEntryDTO["level"] = "info", text = `línea ${id}`): ActivityEntryDTO => ({
  id,
  at: "2026-11-27T19:00:00Z",
  level,
  text,
  detail: null,
});

describe("B4: el registro de actividad", () => {
  it("las líneas nuevas van al final y ninguna se repite", () => {
    const merged = mergeActivity([line(1), line(2)], [line(2), line(3)]);
    expect(merged.map((l) => l.id)).toEqual([1, 2, 3]);
  });

  it("sin líneas nuevas devuelve la misma lista", () => {
    const current = [line(1)];
    expect(mergeActivity(current, [])).toBe(current);
    expect(mergeActivity(current, [line(1)])).toBe(current);
  });

  it("si el backend se reinició, se queda con lo nuevo", () => {
    expect(mergeActivity([line(250), line(251)], [line(1), line(2)]).map((l) => l.id)).toEqual([1, 2]);
  });

  it("no crece sin límite", () => {
    const many = Array.from({ length: MAX_LINES + 50 }, (_, i) => line(i + 1));
    const merged = mergeActivity([], many);
    expect(merged).toHaveLength(MAX_LINES);
    expect(merged[merged.length - 1].id).toBe(MAX_LINES + 50);
  });

  it("se puede ver solo avisos y errores, buscar un texto y ocultar lo anterior", () => {
    const lines = [line(1, "info", "TCP listening"), line(2, "warn", "sin conexión"), line(3, "error", "Falló un guardado"), line(4, "ok", "Muestra TK D7")];
    const all = { filter: "", onlyProblems: false, hiddenUpTo: 0 };
    expect(visibleActivity(lines, { ...all, onlyProblems: true }).map((l) => l.id)).toEqual([2, 3]);
    expect(visibleActivity(lines, { ...all, filter: "tk d7" }).map((l) => l.id)).toEqual([4]);
    expect(visibleActivity(lines, { ...all, hiddenUpTo: 2 }).map((l) => l.id)).toEqual([3, 4]);
  });

  it("el texto se busca también en el detalle del error", () => {
    const lines = [{ ...line(1, "error", "No se pudo escribir"), detail: "IOException: disco lleno" }];
    expect(visibleActivity(lines, { filter: "disco", onlyProblems: false, hiddenUpTo: 0 })).toHaveLength(1);
  });

  it("'limpiar' oculta lo que pasó hasta ese momento, no lo que tenga un número más bajo", () => {
    // se apretó "limpiar" cuando la última línea era la 40, a las 19:00
    const mark = { filter: "", onlyProblems: false, hiddenUpTo: 40, hiddenAt: "2026-11-27T19:00:00Z" };

    // mientras el programa sigue andando: lo anterior queda oculto y lo nuevo se ve
    const sameRun = [line(39), line(40), { ...line(41), at: "2026-11-27T19:05:00Z" }];
    expect(visibleActivity(sameRun, mark).map((l) => l.id)).toEqual([41]);

    // si el programa se reinicia, su registro vuelve a numerar desde 1: son líneas
    // nuevas (de después de las 19:00) aunque su número sea menor que 40
    const afterRestart = [
      { ...line(1), at: "2026-11-27T19:30:00Z" },
      { ...line(2), at: "2026-11-27T19:30:01Z" },
    ];
    expect(visibleActivity(afterRestart, mark).map((l) => l.id)).toEqual([1, 2]);
  });
});

describe("B4: la pantalla Logs", () => {
  beforeEach(() => {
    resetViewState();
    listActivity.mockReset();
  });
  afterEach(() => cleanup());

  it("al entrar muestra lo que ya pasó, y al volver a entrar también", async () => {
    listActivity.mockResolvedValue([line(1, "info", "TCP listening on 0.0.0.0:9980"), line(2, "ok", "Muestra TK D7 del equipo 15003: guardada")]);
    const { LogsView } = await import("@/presentation/views/LogsView");

    const first = render(<LogsView />);
    await waitFor(() => expect(screen.getByText(/Muestra TK D7/)).toBeTruthy());
    expect(listActivity).toHaveBeenCalledWith(0);
    first.unmount();

    render(<LogsView />);
    await waitFor(() => expect(screen.getByText(/TCP listening/)).toBeTruthy());
    expect(screen.getByText(/2 líneas/)).toBeTruthy();
  });

  it("el detalle de un error se ve al lado de la línea", async () => {
    listActivity.mockResolvedValue([{ ...line(1, "error", "No se pudo escribir master.csv"), detail: "IOException: disco lleno" }]);
    const { LogsView } = await import("@/presentation/views/LogsView");

    render(<LogsView />);

    await waitFor(() => expect(screen.getByText(/IOException: disco lleno/)).toBeTruthy());
  });

  it("'limpiar' oculta lo anterior y se puede volver a ver", async () => {
    listActivity.mockResolvedValueOnce([line(1), line(2)]).mockResolvedValue([]);
    const { LogsView } = await import("@/presentation/views/LogsView");

    render(<LogsView />);
    await waitFor(() => expect(screen.getByText("línea 2")).toBeTruthy());

    act(() => screen.getByRole("button", { name: "limpiar" }).click());
    expect(screen.queryByText("línea 2")).toBeNull();

    act(() => screen.getByRole("button", { name: "ver lo anterior" }).click());
    expect(screen.getByText("línea 2")).toBeTruthy();
  });

  it("después de 'limpiar', si el programa se reinició mientras se miraba otra pantalla, lo nuevo se ve", async () => {
    // el registro tenía 40 líneas y se apretó "limpiar"
    listActivity.mockResolvedValueOnce(Array.from({ length: 40 }, (_, i) => line(i + 1))).mockResolvedValue([]);
    const { LogsView } = await import("@/presentation/views/LogsView");
    const first = render(<LogsView />);
    await waitFor(() => expect(screen.getByText("línea 40")).toBeTruthy());
    act(() => screen.getByRole("button", { name: "limpiar" }).click());
    first.unmount(); // se va a otra pantalla

    // el programa se reinicia: su registro empieza de nuevo, con números desde 1
    const restarted = (id: number, text: string): ActivityEntryDTO => ({ ...line(id, "info", text), at: "2026-11-27T19:30:00Z" });
    listActivity.mockReset();
    listActivity.mockResolvedValue([restarted(1, "PAC Collector Api arrancando"), restarted(2, "Api lista")]);

    render(<LogsView />); // se vuelve a Logs

    await waitFor(() => expect(screen.getByText("PAC Collector Api arrancando")).toBeTruthy());
    expect(screen.getByText("Api lista")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "ver lo anterior" })).toBeNull(); // no quedó nada oculto
  });

  it("si no se puede leer el registro, lo dice", async () => {
    listActivity.mockRejectedValue(new Error("sin conexión con el backend"));
    const { LogsView } = await import("@/presentation/views/LogsView");

    render(<LogsView />);

    await waitFor(() => expect(screen.getByRole("alert").textContent).toContain("No se pudo leer el registro"));
  });
});
