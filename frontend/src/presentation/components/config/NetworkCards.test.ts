import { describe, expect, it } from "vitest";
import { parsePorts } from "./NetworkCards";

// C1: los puertos adicionales de impresión se escriben como texto, separados por coma
describe("leer una lista de puertos", () => {
  it.each([
    ["9100", [9100]],
    ["9100, 9101", [9100, 9101]],
    [" 9100 ; 9101  9102 ", [9100, 9101, 9102]],
    ["", []],
  ])("%s", (text, expected) => expect(parsePorts(text)).toEqual(expected));

  it("descarta lo que no es un puerto y no deja repetidos", () => {
    expect(parsePorts("9100, abc, 0, 70000, 9100, 91x0, -5")).toEqual([9100]);
  });
});
