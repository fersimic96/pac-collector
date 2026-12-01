// Pantalla de Correcciones: la grilla de factores. Una fila por analito, una columna
// por punto de muestreo. En cada casilla: el factor y, si hace falta, lo que se suma.
//   corregido = valor del equipo × factor + suma
import { useState } from "react";
import { CorrectionGrid, type CorrectionDraft, type GridCell } from "@/domain/entities/CorrectionGrid";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { Card, inputStyle } from "@/presentation/components/common/FormControls";
import { MONO, cellInput, smallBtn, tdStyle, thStyle } from "@/presentation/components/corrections/styles";

// los datos de identificación (nombre del equipo, ID de LIMS) no son resultados
const NOT_RESULTS = "Identificación";

export function FactorsCard({
  draft,
  type,
  onCell,
  onFillRow,
  onDecimals,
  onAddRow,
  onRemoveRow,
}: {
  draft: CorrectionDraft;
  type: InstrumentTypeOutputDTO | undefined;
  onCell: (analyte: string, pointKey: string, patch: Partial<GridCell>) => void;
  onFillRow: (analyte: string, fromPointKey: string) => void;
  onDecimals: (analyte: string, decimals: string) => void;
  onAddRow: (analyte: string) => void;
  onRemoveRow: (analyte: string) => void;
}) {
  const [toAdd, setToAdd] = useState("");
  const fields = type?.fields ?? {};
  const available = Object.entries(fields).filter(
    ([key, f]) => f.group !== NOT_RESULTS && !draft.rows.some((r) => r.analyte === key),
  );
  const first = draft.points[0];

  return (
    <Card title="Factores por analito y punto de muestreo">
      <p style={{ margin: 0, fontSize: 11, color: "var(--fg-muted)" }}>
        Valor corregido = valor del equipo × <strong>factor</strong> + <strong>suma</strong>. Una casilla sin factor
        quiere decir que ese analito no se corrige en ese punto. Los decimales son los del valor corregido; vacío =
        los mismos que trae el valor del equipo.
      </p>

      {draft.points.length === 0 ? (
        <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Primero hay que cargar al menos un punto de muestreo.</div>
      ) : draft.rows.length === 0 ? (
        <div style={{ color: "var(--fg-dim)", fontSize: 12 }}>Todavía no hay analitos con corrección.</div>
      ) : (
        <div style={{ overflowX: "auto" }}>
          <table style={{ borderCollapse: "collapse" }}>
            <thead>
              <tr>
                <th scope="col" style={thStyle}>Analito</th>
                <th scope="col" style={thStyle}>Decimales</th>
                {draft.points.map((p) => (
                  <th key={p.key} scope="col" style={{ ...thStyle, fontFamily: MONO, color: "var(--fg)" }}>
                    {p.id || "(sin nombre)"}
                  </th>
                ))}
                <th scope="col" style={thStyle}><span className="pac-sr-only">Acciones</span></th>
              </tr>
            </thead>
            <tbody>
              {draft.rows.map((row) => (
                <tr key={row.analyte}>
                  <th scope="row" style={{ ...tdStyle, textAlign: "left", fontWeight: 500, whiteSpace: "nowrap" }}>
                    <span style={{ fontFamily: MONO }}>{row.analyte}</span>
                    {fields[row.analyte] && fields[row.analyte].label !== row.analyte && (
                      <span style={{ color: "var(--fg-muted)", fontWeight: 400 }}> · {fields[row.analyte].label}</span>
                    )}
                    {!fields[row.analyte] && type && (
                      <span style={{ color: "var(--amber)", fontWeight: 400 }}> · este equipo no tiene ese resultado</span>
                    )}
                  </th>
                  <td style={tdStyle}>
                    <input
                      aria-label={`Decimales de ${row.analyte}`}
                      value={row.decimals}
                      inputMode="numeric"
                      placeholder="igual"
                      onChange={(e) => onDecimals(row.analyte, e.currentTarget.value)}
                      style={{ ...cellInput, width: 48 }}
                    />
                  </td>
                  {draft.points.map((p) => {
                    const cell = CorrectionGrid.cell(row, p.key);
                    const where = `${row.analyte} en ${p.id || "el punto sin nombre"}`;
                    return (
                      <td key={p.key} style={{ ...tdStyle, whiteSpace: "nowrap" }}>
                        <input
                          aria-label={`Factor de ${where}`}
                          value={cell.slope}
                          inputMode="decimal"
                          placeholder="factor"
                          onChange={(e) => onCell(row.analyte, p.key, { slope: e.currentTarget.value })}
                          style={{ ...cellInput, width: 70 }}
                        />
                        <span style={{ color: "var(--fg-dim)", padding: "0 4px" }}>+</span>
                        <input
                          aria-label={`Suma de ${where}`}
                          value={cell.intercept}
                          inputMode="decimal"
                          placeholder="0"
                          onChange={(e) => onCell(row.analyte, p.key, { intercept: e.currentTarget.value })}
                          style={{ ...cellInput, width: 52 }}
                        />
                      </td>
                    );
                  })}
                  <td style={{ ...tdStyle, whiteSpace: "nowrap" }}>
                    {draft.points.length > 1 && first && (
                      <button
                        type="button"
                        onClick={() => onFillRow(row.analyte, first.key)}
                        aria-label={`Copiar el factor de ${first.id || "el primer punto"} a toda la fila de ${row.analyte}`}
                        title={`Copia a toda la fila lo que dice en ${first.id || "el primer punto"}`}
                        style={{ ...smallBtn, marginRight: 6 }}
                      >
                        Igualar la fila
                      </button>
                    )}
                    <button type="button" onClick={() => onRemoveRow(row.analyte)} aria-label={`Quitar ${row.analyte}`} style={smallBtn}>
                      Quitar
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      <div style={{ display: "flex", gap: 8, alignItems: "center" }}>
        <select
          aria-label="Analito para agregar"
          value={toAdd}
          onChange={(e) => setToAdd(e.currentTarget.value)}
          style={{ ...inputStyle, width: 260 }}
        >
          <option value="">Elegir un analito…</option>
          {available.map(([key, f]) => (
            <option key={key} value={key}>
              {f.label === key ? key : `${key} — ${f.label}`}
            </option>
          ))}
        </select>
        <button
          type="button"
          disabled={toAdd === ""}
          onClick={() => {
            onAddRow(toAdd);
            setToAdd("");
          }}
          style={smallBtn}
        >
          + Agregar analito
        </button>
      </div>
    </Card>
  );
}
