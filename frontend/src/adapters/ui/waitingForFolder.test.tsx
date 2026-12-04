import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import type { InstrumentOutputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { deliveryLine, routeSaveLines, waitingLine } from "./waitingForFolder";
import { EquipmentRoutePanel } from "@/presentation/components/config/EquipmentRoutePanel";

// Las muestras que llegan cuando el equipo todavía no tiene carpeta destino quedan
// esperando y bajan solas al cargarla. Acá: lo que la pantalla de Configuración dice.

// la descripción de los tipos de equipo la da el backend: en estos tests no hace falta
vi.mock("@/adapters/ui/instrumentTypes", () => ({ useInstrumentTypes: () => ({}) }));

const optiDist: InstrumentOutputDTO = {
  serial: "15003",
  analyzerType: "OptiDist",
  alias: null,
  lastIp: "192.168.1.113",
  firmware: null,
  firstSeenAt: "2026-12-02T13:00:00Z",
  lastSeenAt: "2026-12-02T13:00:00Z",
  totalSamples: 3,
  enabled: true,
  connection: "poll",
  notes: null,
  pollPort: 8825,
  pollIntervalMs: 1000,
  pollReadResults: true,
  pollAckResults: false,
  online: true,
  addressUnavailable: false,
  waitingForFolder: 0,
};

afterEach(cleanup);

describe("cuántas muestras esperan carpeta", () => {
  it("si no espera ninguna, no dice nada", () => {
    expect(waitingLine(0, false)).toBeNull();
    expect(waitingLine(0, true)).toBeNull();
  });

  it("sin carpeta cargada: dice cuántas esperan y que bajan solas al cargarla", () => {
    expect(waitingLine(3, false)).toEqual({
      tone: "warn",
      text:
        "3 muestras de este equipo esperan carpeta: llegaron cuando todavía no tenía una. " +
        "Cuando la cargues, bajan solas a esa carpeta, de la más vieja a la más nueva.",
    });
  });

  it("una sola: en singular", () => {
    expect(waitingLine(1, false)?.text).toBe(
      "1 muestra de este equipo espera carpeta: llegó cuando todavía no tenía una. Cuando la cargues, baja sola a esa carpeta.",
    );
  });

  it("con la carpeta cargada y muestras sin bajar: algo falló, y dice cuándo se reintenta", () => {
    expect(waitingLine(2, true)?.text).toBe(
      "2 muestras de este equipo todavía no bajaron a la carpeta. Se vuelve a intentar al guardar la carpeta y al iniciar el programa.",
    );
  });
});

describe("cómo terminó la bajada", () => {
  it("bajaron todas", () => {
    expect(deliveryLine({ serial: "15003", written: 3, failed: 0, remaining: 0, error: null })).toEqual({
      tone: "ok",
      text: "Bajaron 3 muestras a la carpeta.",
    });
    expect(deliveryLine({ serial: "15003", written: 1, failed: 0, remaining: 0, error: null }).text).toBe(
      "Bajó 1 muestra a la carpeta.",
    );
  });

  it("bajaron algunas y después falló: dice el motivo y cuántas quedan", () => {
    expect(
      deliveryLine({ serial: "15003", written: 1, failed: 1, remaining: 2, error: "write hot folder: sin permiso" }),
    ).toEqual({
      tone: "warn",
      text: "Bajó 1 muestra a la carpeta y después falló: write hot folder: sin permiso. Quedan 2 esperando.",
    });
  });

  it("no pudo escribir ninguna", () => {
    expect(
      deliveryLine({ serial: "15003", written: 0, failed: 1, remaining: 1, error: "cannot create /export/x" }).text,
    ).toBe("No se pudo escribir en la carpeta: cannot create /export/x. Queda 1 esperando.");
  });
});

describe("la pantalla de Configuración", () => {
  const noop = () => undefined;

  it("un equipo con muestras esperando lo dice, en la lista y debajo de la carpeta", () => {
    render(
      <EquipmentRoutePanel
        instruments={[{ ...optiDist, waitingForFolder: 3 }]}
        routes={{}}
        onChange={noop}
        onPickFolder={noop}
      />,
    );

    expect(screen.getByRole("option", { name: /15003 · OptiDist · 3 esperando carpeta/ })).toBeTruthy();
    expect(screen.getByRole("status").textContent).toContain("3 muestras de este equipo esperan carpeta");
  });

  it("un equipo sin muestras esperando no muestra ningún aviso", () => {
    render(<EquipmentRoutePanel instruments={[optiDist]} routes={{}} onChange={noop} onPickFolder={noop} />);

    expect(screen.queryByRole("status")).toBeNull();
    expect(screen.getByRole("option", { name: /15003 · OptiDist$/ })).toBeTruthy();
  });

  it("cuando termina la bajada, dice cuántas bajaron", () => {
    render(
      <EquipmentRoutePanel
        instruments={[optiDist]}
        routes={{ "15003": { hotFolderFormat: "lims_ethernet", hotFolderDir: "/export/LB_706", alias: null } }}
        deliveries={{ "15003": { serial: "15003", written: 3, failed: 0, remaining: 0, error: null } }}
        onChange={noop}
        onPickFolder={noop}
      />,
    );

    expect(screen.getByRole("status").textContent).toBe("Bajaron 3 muestras a la carpeta.");
  });

  it("lo de un equipo no se muestra en otro", () => {
    render(
      <EquipmentRoutePanel
        instruments={[optiDist, { ...optiDist, serial: "05593", waitingForFolder: 2 }]}
        routes={{}}
        deliveries={{ "05593": { serial: "05593", written: 5, failed: 0, remaining: 0, error: null } }}
        onChange={noop}
        onPickFolder={noop}
      />,
    );

    // el primero de la lista es el 05593: muestra lo suyo
    const lines = screen.getAllByRole("status").map((n) => n.textContent);
    expect(lines).toHaveLength(2);
    expect(lines[0]).toContain("2 muestras de este equipo esperan carpeta");
    expect(lines[1]).toBe("Bajaron 5 muestras a la carpeta.");
  });
});

describe("la carpeta mal escrita", () => {
  const noop = () => undefined;
  const windowsFolder = '"C:\lims\entrada" es una carpeta de Windows, y el programa corre dentro de Docker, donde esa carpeta no existe.';
  const missing = 'La carpeta "/export/LB_70" no existía. Si tenía que ser una carpeta que ya existe, revisá cómo está escrita.';

  it("si el backend no la guardó, lo dice primero y después el motivo", () => {
    expect(routeSaveLines({ saved: false, reasons: [windowsFolder] })).toEqual([
      { tone: "error", text: `No se guardó. ${windowsFolder}` },
    ]);
  });

  it("si la guardó con avisos, van como avisos; sin avisos no hay nada que decir", () => {
    expect(routeSaveLines({ saved: true, warnings: [missing] })).toEqual([{ tone: "warn", text: missing }]);
    expect(routeSaveLines({ saved: true, warnings: [] })).toEqual([]);
  });

  it("el motivo de un rechazo se ve debajo de la carpeta, como alerta", () => {
    render(
      <EquipmentRoutePanel
        instruments={[optiDist]}
        routes={{}}
        notices={{ "15003": routeSaveLines({ saved: false, reasons: [windowsFolder] }) }}
        onChange={noop}
        onPickFolder={noop}
      />,
    );

    expect(screen.getByRole("alert").textContent).toBe(`No se guardó. ${windowsFolder}`);
  });

  it("un aviso se ve debajo de la carpeta, y solo en su equipo", () => {
    render(
      <EquipmentRoutePanel
        instruments={[optiDist]}
        routes={{ "15003": { hotFolderFormat: "lims_ethernet", hotFolderDir: "/export/LB_70", alias: null } }}
        notices={{ "15003": [{ tone: "warn", text: missing }], "05593": [{ tone: "error", text: "otro equipo" }] }}
        onChange={noop}
        onPickFolder={noop}
      />,
    );

    expect(screen.getByRole("status").textContent).toBe(missing);
    expect(screen.queryByRole("alert")).toBeNull();
  });
});
