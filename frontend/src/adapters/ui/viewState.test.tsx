import { describe, it, expect, beforeEach } from "vitest";
import { act, render, screen } from "@testing-library/react";
import { resetViewState, useViewState } from "./viewState";

function Counter() {
  const [n, setN] = useViewState("test.counter", 0);
  return <button onClick={() => setN(n + 1)}>valor {n}</button>;
}

describe("useViewState", () => {
  beforeEach(() => resetViewState());

  it("conserva el valor cuando la pantalla se destruye y se vuelve a crear", () => {
    const first = render(<Counter />);
    act(() => screen.getByRole("button").click());
    act(() => screen.getByRole("button").click());
    expect(screen.getByRole("button").textContent).toBe("valor 2");

    first.unmount();
    render(<Counter />);

    expect(screen.getByRole("button").textContent).toBe("valor 2");
  });

  it("dos pantallas con la misma clave ven el mismo valor", () => {
    render(
      <>
        <Counter />
        <Counter />
      </>,
    );
    act(() => screen.getAllByRole("button")[0].click());

    expect(screen.getAllByRole("button").map((b) => b.textContent)).toEqual(["valor 1", "valor 1"]);
  });
});
