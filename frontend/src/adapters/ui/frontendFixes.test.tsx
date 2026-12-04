import { afterEach, describe, expect, it, vi } from "vitest";
import { act, render, screen, waitFor } from "@testing-library/react";
import { compareValues, nextSort, sortRows } from "./sorting";
import { toggleSelection } from "./selectionColors";
import { useDebounced, useLoad } from "./useLoad";
import { ApiError, request } from "@/infrastructure/api/httpClient";
import { ErrorNotice, SortHeader } from "@/presentation/components/common/Feedback";

// los arreglos de la sección 3 del análisis (frontend)

describe("orden de tablas", () => {
  const rows = [
    { serial: "8035", operator: "lucia", samples: 10 },
    { serial: "2125", operator: "ANA", samples: 9 },
    { serial: "1216", operator: null, samples: 120 },
  ];
  const valueOf = {
    serial: (r: (typeof rows)[number]) => r.serial,
    operator: (r: (typeof rows)[number]) => r.operator,
    samples: (r: (typeof rows)[number]) => r.samples,
  };

  it("tocar una columna ordena de menor a mayor; tocarla de nuevo invierte", () => {
    const first = nextSort(null, "serial");
    expect(first).toEqual({ key: "serial", descending: false });
    expect(nextSort(first, "serial")).toEqual({ key: "serial", descending: true });
    expect(nextSort(first, "operator")).toEqual({ key: "operator", descending: false });
  });

  it("ordena textos sin distinguir mayúsculas", () => {
    expect(sortRows(rows, { key: "operator", descending: false }, valueOf).map((r) => r.operator)).toEqual(["ANA", "lucia", null]);
  });

  it("los vacíos van al final en los dos sentidos", () => {
    expect(sortRows(rows, { key: "operator", descending: true }, valueOf).map((r) => r.operator)).toEqual(["lucia", "ANA", null]);
  });

  it("ordena números por su valor, no como texto", () => {
    expect(sortRows(rows, { key: "samples", descending: false }, valueOf).map((r) => r.samples)).toEqual([9, 10, 120]);
    expect(compareValues("9", "10", false)).toBeLessThan(0);
  });

  it("sin orden elegido deja la lista como vino, y nunca cambia la original", () => {
    const copy = [...rows];
    expect(sortRows(rows, null, valueOf)).toEqual(copy);
    sortRows(rows, { key: "serial", descending: false }, valueOf);
    expect(rows).toEqual(copy);
  });

  it("el encabezado es un botón y dice cómo está ordenada la columna", () => {
    const onSort = vi.fn();
    render(
      <table>
        <thead>
          <tr>
            <SortHeader label="Serie" sortKey="serial" sort={{ key: "serial", descending: true }} onSort={onSort} />
            <SortHeader label="Operador" sortKey="operator" sort={{ key: "serial", descending: true }} onSort={onSort} />
            <SortHeader label="Resultado" sort={{ key: "serial", descending: true }} onSort={onSort} />
          </tr>
        </thead>
      </table>,
    );
    const headers = screen.getAllByRole("columnheader");
    expect(headers[0].getAttribute("aria-sort")).toBe("descending");
    expect(headers[1].getAttribute("aria-sort")).toBe("none");
    expect(headers[2].getAttribute("aria-sort")).toBeNull();
    expect(screen.getAllByRole("button")).toHaveLength(2);

    act(() => screen.getByRole("button", { name: /Operador/ }).click());
    expect(onSort).toHaveBeenCalledWith("operator");
  });
});

describe("colores de las muestras a comparar", () => {
  const palette = ["azul", "verde", "ambar"];

  it("cada muestra recibe el primer color libre", () => {
    let sel = toggleSelection(new Map(), "a", palette);
    sel = toggleSelection(sel, "b", palette);
    expect([...sel.entries()]).toEqual([["a", "azul"], ["b", "verde"]]);
  });

  it("al sacar una muestra, las demás conservan su color", () => {
    let sel = toggleSelection(new Map(), "a", palette);
    sel = toggleSelection(sel, "b", palette);
    sel = toggleSelection(sel, "a", palette);
    expect(sel.get("b")).toBe("verde");

    // la que entra después toma el color que quedó libre
    sel = toggleSelection(sel, "c", palette);
    expect(sel.get("c")).toBe("azul");
    expect(sel.get("b")).toBe("verde");
  });

  it("sin colores libres no agrega nada", () => {
    let sel = new Map<string, string>() as ReadonlyMap<string, string>;
    for (const id of ["a", "b", "c"]) sel = toggleSelection(sel, id, palette);
    expect(toggleSelection(sel, "d", palette)).toBe(sel);
  });

  it("no cambia la selección anterior", () => {
    const before = toggleSelection(new Map(), "a", palette);
    toggleSelection(before, "b", palette);
    expect(before.size).toBe(1);
  });
});

describe("pedidos al backend", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });

  // un backend que nunca contesta, pero respeta la cancelación
  const hangingFetch = () =>
    vi.fn(
      (_url: string, init?: RequestInit) =>
        new Promise<Response>((_resolve, reject) => {
          init?.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
        }),
    );

  it("un pedido sin respuesta se da por perdido al pasar el tiempo límite", async () => {
    vi.stubGlobal("fetch", hangingFetch());

    const error = await request("GET", "/api/config", undefined, { timeoutMs: 30 }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(0);
    expect((error as ApiError).message).toContain("no respondió");
  });

  it("un pedido cancelado desde afuera no se informa como error del backend", async () => {
    vi.stubGlobal("fetch", hangingFetch());
    const controller = new AbortController();

    const pending = request("GET", "/api/config", undefined, { signal: controller.signal }).catch((e: unknown) => e);
    controller.abort();
    const error = await pending;

    expect(error).toBeInstanceOf(DOMException);
    expect((error as DOMException).name).toBe("AbortError");
  });
});

describe("carga de datos de una pantalla", () => {
  function Screen({ load }: { load: () => Promise<string[]> }) {
    const { data, error, loading, reload } = useLoad(load, []);
    return (
      <div>
        {error && <ErrorNotice message={error} onRetry={reload} />}
        <p data-testid="state">{loading ? "cargando" : "listo"}</p>
        <ul>{(data ?? []).map((x) => <li key={x}>{x}</li>)}</ul>
      </div>
    );
  }

  it("si el pedido falla muestra el error con reintento, y al reintentar carga", async () => {
    const load = vi
      .fn<() => Promise<string[]>>()
      .mockRejectedValueOnce(new Error("backend caído"))
      .mockResolvedValueOnce(["OptiPMD"]);
    render(<Screen load={load} />);

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("backend caído");

    act(() => screen.getByRole("button", { name: "Reintentar" }).click());

    expect(await screen.findByText("OptiPMD")).toBeTruthy();
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("si un refresco falla, lo que ya estaba cargado sigue en pantalla", async () => {
    const load = vi
      .fn<() => Promise<string[]>>()
      .mockResolvedValueOnce(["OptiPMD"])
      .mockRejectedValueOnce(new Error("sin red"));

    function WithRefresh() {
      const { data, error, reload } = useLoad(load, []);
      return (
        <div>
          <button onClick={reload}>refrescar</button>
          {error && <p role="alert">{error}</p>}
          <ul>{(data ?? []).map((x) => <li key={x}>{x}</li>)}</ul>
        </div>
      );
    }
    render(<WithRefresh />);
    await screen.findByText("OptiPMD");

    act(() => screen.getByRole("button", { name: "refrescar" }).click());

    await screen.findByRole("alert");
    expect(screen.getByText("OptiPMD")).toBeTruthy();
  });

  it("al salir un pedido nuevo, la respuesta del anterior se ignora", async () => {
    const answers: Array<(v: string[]) => void> = [];
    const signals: AbortSignal[] = [];
    function Search({ text }: { text: string }) {
      const { data } = useLoad(
        (signal) => {
          signals.push(signal);
          return new Promise<string[]>((resolve) => answers.push(resolve));
        },
        [text],
      );
      return <p data-testid="result">{(data ?? []).join(",")}</p>;
    }
    const view = render(<Search text="2" />);
    view.rerender(<Search text="21" />);
    await waitFor(() => expect(answers).toHaveLength(2));

    expect(signals[0].aborted).toBe(true);
    // la respuesta vieja llega DESPUÉS que la nueva: no tiene que pisarla
    await act(async () => {
      answers[1](["2125"]);
      answers[0](["2125", "1216", "8235"]);
    });

    expect(screen.getByTestId("result").textContent).toBe("2125");
  });
});

describe("espera al escribir en un filtro", () => {
  afterEach(() => vi.useRealTimers());

  it("recién avisa cuando se dejó de escribir", () => {
    vi.useFakeTimers();
    function Field({ text }: { text: string }) {
      return <p data-testid="settled">{useDebounced(text, 300)}</p>;
    }
    const view = render(<Field text="" />);
    for (const text of ["2", "21", "212", "2125"]) {
      view.rerender(<Field text={text} />);
      act(() => {
        vi.advanceTimersByTime(100);
      });
    }
    expect(screen.getByTestId("settled").textContent).toBe("");

    act(() => {
      vi.advanceTimersByTime(300);
    });
    expect(screen.getByTestId("settled").textContent).toBe("2125");
  });
});
