import type { CorrectionRuleDTO, CorrectionRuleSetDTO, MissingRulePolicy, SamplePointDTO } from "@/domain/outputDTO/CorrectionOutputDTO";

// LA GRILLA DEL EDITOR DE REGLAS: una fila por analito, una columna por punto de
// muestreo, y en cada casilla el factor y lo que se suma.
//
// El backend guarda "reglas" (un analito, una lista de puntos, un factor). La
// pantalla trabaja con casillas, que es como lo piensa quien carga los factores.
// Acá se pasa de una forma a la otra. Sin React.
//
// Lo que se escribe en una casilla se guarda como TEXTO mientras se edita: así se
// puede estar a medio escribir ("0," o "-") sin que la pantalla lo cambie.

export interface GridCell {
  // el factor. Vacío = este analito no lleva corrección en este punto
  slope: string;
  // lo que se suma después de multiplicar. Vacío = 0
  intercept: string;
}

export interface GridRow {
  analyte: string;
  // cuántos decimales lleva el corregido. Vacío = los mismos que el valor del equipo
  decimals: string;
  // por la clave interna del punto (DraftPoint.key), no por su identificador: así
  // cambiarle el nombre a un punto no mueve ni pisa sus casillas
  cells: Record<string, GridCell>;
}

export interface DraftPoint {
  // clave interna, fija mientras dura la edición
  key: string;
  id: string;
  // las formas de escribirlo, separadas por coma
  names: string;
}

export interface CorrectionDraft {
  analyzerType: string;
  enabled: boolean;
  samplePointField: string;
  points: DraftPoint[];
  rows: GridRow[];
  // identificadores que no son ensayos, separados por coma
  ignoreSampleIds: string;
  whenAnalyteHasNoRule: MissingRulePolicy;
  // la versión guardada de la que salió este borrador (0 = ninguna)
  version: number;
  savedAt: string | null;
}

export const SAMPLE_IDENTIFIER_FIELD = "sampleIdentifier";

const EMPTY_CELL: GridCell = { slope: "", intercept: "" };

function splitList(text: string): string[] {
  return text
    .split(",")
    .map((s) => s.trim())
    .filter((s) => s.length > 0);
}

// lee un número escrito por una persona: acepta coma decimal. null si no es un número.
export function parseNumber(text: string): number | null {
  const clean = text.trim().replace(",", ".");
  if (clean === "" || !/^[-+]?(\d+\.?\d*|\.\d+)$/.test(clean)) return null;
  const n = Number(clean);
  return Number.isFinite(n) ? n : null;
}

export const CorrectionGrid = {
  // un borrador vacío para un tipo de equipo que todavía no tiene reglas
  empty(analyzerType: string): CorrectionDraft {
    return {
      analyzerType,
      enabled: false,
      samplePointField: SAMPLE_IDENTIFIER_FIELD,
      points: [],
      rows: [],
      ignoreSampleIds: "",
      whenAnalyteHasNoRule: "hold",
      version: 0,
      savedAt: null,
    };
  },

  // de las reglas guardadas a la grilla. Los grupos se abren: cada punto del grupo
  // queda con su casilla.
  fromRuleSet(rules: CorrectionRuleSetDTO): CorrectionDraft {
    const groups = rules.samplePoint.groups ?? {};
    const expand = (points: string[]): string[] =>
      points.flatMap((p) => {
        if (!p.startsWith("@")) return [p];
        const group = Object.keys(groups).find((g) => g.toLowerCase() === p.slice(1).toLowerCase());
        return group ? groups[group] : [];
      });

    const points: DraftPoint[] = rules.samplePoint.points.map((p, i) => ({ key: `p${i + 1}`, id: p.id, names: p.names.join(", ") }));
    const keyOf = (id: string) => points.find((p) => p.id.toLowerCase() === id.toLowerCase())?.key;

    // Los decimales se editan por fila. Si las reglas de un analito traen decimales
    // distintos según el punto, la fila toma los de la primera.
    const rows: GridRow[] = [];
    for (const rule of rules.rules) {
      let row = rows.find((r) => r.analyte === rule.analyte);
      if (!row) {
        row = { analyte: rule.analyte, decimals: rule.decimals === null ? "" : String(rule.decimals), cells: {} };
        rows.push(row);
      }
      for (const point of expand(rule.points)) {
        const key = keyOf(point);
        if (key) row.cells[key] = { slope: String(rule.slope), intercept: rule.intercept === 0 ? "" : String(rule.intercept) };
      }
    }
    return {
      analyzerType: rules.analyzerType,
      enabled: rules.enabled,
      samplePointField: rules.samplePoint.field || SAMPLE_IDENTIFIER_FIELD,
      points,
      rows,
      ignoreSampleIds: rules.ignoreSampleIds.join(", "),
      whenAnalyteHasNoRule: rules.whenAnalyteHasNoRule,
      version: rules.version,
      savedAt: rules.savedAt,
    };
  },

  cell(row: GridRow, pointKey: string): GridCell {
    return row.cells[pointKey] ?? EMPTY_CELL;
  },

  // lo que impide armar las reglas, en palabras para quien las está cargando.
  // Lo demás (nombres repetidos, analitos que el equipo no tiene) lo revisa el backend.
  problems(draft: CorrectionDraft): string[] {
    const problems: string[] = [];
    const ids = new Set<string>();
    for (const p of draft.points) {
      const id = p.id.trim();
      if (id === "") problems.push("Hay un punto de muestreo sin identificador.");
      else if (ids.has(id.toLowerCase())) problems.push(`El punto de muestreo ${id} está repetido.`);
      else ids.add(id.toLowerCase());
      if (id !== "" && splitList(p.names).length === 0) problems.push(`El punto ${id} no tiene ninguna forma de escribirse.`);
    }
    for (const row of draft.rows) {
      if (row.decimals.trim() !== "") {
        const d = parseNumber(row.decimals);
        if (d === null || !Number.isInteger(d) || d < 0 || d > 10)
          problems.push(`${row.analyte}: los decimales tienen que ser un número entero de 0 a 10.`);
      }
      for (const p of draft.points) {
        const cell = CorrectionGrid.cell(row, p.key);
        const label = `${row.analyte} en ${p.id.trim() || "(punto sin nombre)"}`;
        if (cell.slope.trim() === "") {
          if (cell.intercept.trim() !== "") problems.push(`${label}: falta el factor.`);
          continue;
        }
        const slope = parseNumber(cell.slope);
        if (slope === null) problems.push(`${label}: el factor "${cell.slope}" no es un número.`);
        else if (slope === 0) problems.push(`${label}: el factor no puede ser 0.`);
        if (cell.intercept.trim() !== "" && parseNumber(cell.intercept) === null)
          problems.push(`${label}: lo que se suma, "${cell.intercept}", no es un número.`);
      }
    }
    return problems;
  },

  // De la grilla a las reglas que entiende el backend. Las casillas de una fila que
  // tienen el mismo factor salen como una sola regla, con su lista de puntos.
  // Hay que llamarla solo si problems() no encontró nada.
  toRuleSet(draft: CorrectionDraft): CorrectionRuleSetDTO {
    const points: SamplePointDTO[] = draft.points.map((p) => ({ id: p.id.trim(), names: splitList(p.names) }));
    const rules: CorrectionRuleDTO[] = [];
    for (const row of draft.rows) {
      const decimals = row.decimals.trim() === "" ? null : parseNumber(row.decimals);
      const byValue = new Map<string, CorrectionRuleDTO>();
      for (const p of draft.points) {
        const cell = CorrectionGrid.cell(row, p.key);
        const slope = parseNumber(cell.slope);
        if (slope === null) continue; // casilla vacía: sin corrección en ese punto
        const intercept = parseNumber(cell.intercept) ?? 0;
        const value = `${slope}|${intercept}`;
        let rule = byValue.get(value);
        if (!rule) {
          rule = { analyte: row.analyte, points: [], slope, intercept, decimals };
          byValue.set(value, rule);
          rules.push(rule);
        }
        rule.points.push(p.id.trim());
      }
    }
    return {
      analyzerType: draft.analyzerType,
      enabled: draft.enabled,
      samplePoint: { field: draft.samplePointField || SAMPLE_IDENTIFIER_FIELD, points, groups: {} },
      rules,
      ignoreSampleIds: splitList(draft.ignoreSampleIds),
      whenAnalyteHasNoRule: draft.whenAnalyteHasNoRule,
      version: draft.version,
      savedAt: draft.savedAt,
    };
  },

  // ── cambios sobre el borrador. Devuelven uno nuevo; no tocan el que reciben. ──

  setCell(draft: CorrectionDraft, analyte: string, pointKey: string, patch: Partial<GridCell>): CorrectionDraft {
    return {
      ...draft,
      rows: draft.rows.map((r) =>
        r.analyte === analyte ? { ...r, cells: { ...r.cells, [pointKey]: { ...CorrectionGrid.cell(r, pointKey), ...patch } } } : r,
      ),
    };
  },

  // copia la casilla de un punto a todos los demás puntos de esa fila
  fillRow(draft: CorrectionDraft, analyte: string, fromPointKey: string): CorrectionDraft {
    return {
      ...draft,
      rows: draft.rows.map((r) => {
        if (r.analyte !== analyte) return r;
        const source = CorrectionGrid.cell(r, fromPointKey);
        return { ...r, cells: Object.fromEntries(draft.points.map((p) => [p.key, { ...source }])) };
      }),
    };
  },

  addRow(draft: CorrectionDraft, analyte: string): CorrectionDraft {
    if (analyte === "" || draft.rows.some((r) => r.analyte === analyte)) return draft;
    return { ...draft, rows: [...draft.rows, { analyte, decimals: "", cells: {} }] };
  },

  removeRow(draft: CorrectionDraft, analyte: string): CorrectionDraft {
    return { ...draft, rows: draft.rows.filter((r) => r.analyte !== analyte) };
  },

  setRowDecimals(draft: CorrectionDraft, analyte: string, decimals: string): CorrectionDraft {
    return { ...draft, rows: draft.rows.map((r) => (r.analyte === analyte ? { ...r, decimals } : r)) };
  },

  addPoint(draft: CorrectionDraft): CorrectionDraft {
    // una clave que no esté usada
    const used = new Set(draft.points.map((p) => p.key));
    let n = draft.points.length + 1;
    while (used.has(`p${n}`)) n++;
    return { ...draft, points: [...draft.points, { key: `p${n}`, id: "", names: "" }] };
  },

  // cambia el identificador o los nombres de un punto. Sus casillas no se tocan.
  setPoint(draft: CorrectionDraft, key: string, patch: Partial<{ id: string; names: string }>): CorrectionDraft {
    return { ...draft, points: draft.points.map((p) => (p.key === key ? { ...p, ...patch } : p)) };
  },

  // quita un punto, con sus casillas
  removePoint(draft: CorrectionDraft, key: string): CorrectionDraft {
    return {
      ...draft,
      points: draft.points.filter((p) => p.key !== key),
      rows: draft.rows.map((r) => ({ ...r, cells: Object.fromEntries(Object.entries(r.cells).filter(([k]) => k !== key)) })),
    };
  },
};
