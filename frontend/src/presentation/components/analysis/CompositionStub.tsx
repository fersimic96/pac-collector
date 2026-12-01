// Pantalla de Análisis: la tabla de composición (muchos resultados por muestra, como el OptiFuel).
import { useSortedRows } from "@/adapters/ui/sorting";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { SortHeader } from "@/presentation/components/common/Feedback";
import { tdStyle, thStyle } from "@/presentation/components/analysis/styles";

// el valor de un campo como número si lo es, para que la columna ordene por valor
function numericOrText(text: string | undefined): number | string | null {
  if (text === undefined || text === "") return null;
  const n = Number(text.replace(",", "."));
  return Number.isFinite(n) ? n : text;
}

// Las columnas son los campos que declara el plugin del equipo y que traen un número en
// alguna de las muestras elegidas. No hay una lista de componentes escrita en la pantalla.
function compositionFields(samples: SampleOutputDTO[], type: InstrumentTypeOutputDTO | undefined): string[] {
  const declared = Object.keys(type?.fields ?? {});
  return declared.filter((key) => samples.some((s) => typeof numericOrText(s.extra[key]) === "number"));
}

export function CompositionStub({ samples, type }: { samples: SampleOutputDTO[]; type: InstrumentTypeOutputDTO | undefined }) {
  const fields = compositionFields(samples, type);
  const { sorted, sort, toggle } = useSortedRows(samples, {
    sample: (s) => s.sampleIdentifier,
    ...Object.fromEntries(fields.map((f) => [f, (s: SampleOutputDTO) => numericOrText(s.extra[f])])),
  });
  return (
    <div>
      <h3 style={{ margin: "0 0 12px", fontSize: 13 }}>
        Composición · {samples.length} muestra{samples.length === 1 ? "" : "s"}
      </h3>
      <table style={{ width: "100%", fontSize: 12, borderCollapse: "collapse" }}>
        <thead>
          <tr>
            <SortHeader label="Muestra" sortKey="sample" sort={sort} onSort={toggle} style={thStyle} />
            {fields.map((f) => (
              <SortHeader
                key={f}
                label={type?.fields[f]?.unit ? `${type.fields[f].label || f} (${type.fields[f].unit})` : type?.fields[f]?.label || f}
                sortKey={f}
                sort={sort}
                onSort={toggle}
                style={thStyle}
              />
            ))}
          </tr>
        </thead>
        <tbody>
          {sorted.map((s) => (
            <tr key={s.uuid}>
              <td style={tdStyle}>{s.sampleIdentifier}</td>
              {fields.map((f) => (
                <td key={f} style={{ ...tdStyle, fontFamily: "ui-monospace, monospace" }}>
                  {s.extra[f] ?? "—"}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
