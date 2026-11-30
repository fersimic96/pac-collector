import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { AppliedCorrectionDTO, CorrectionStatus, SampleCorrectionDTO } from "@/domain/outputDTO/CorrectionOutputDTO";

// Reglas de la corrección de valores que usan las pantallas. Sin React.
export const Correction = {
  // LA MUESTRA COMO SE INFORMA: una copia con los valores corregidos en lugar de los
  // que mandó el equipo. Es lo mismo que sale en los archivos para el LIMS. Una
  // muestra sin corrección (o retenida) se devuelve tal cual.
  //
  // sample.extra son SIEMPRE los valores del equipo; por eso lo que se muestra como
  // resultado pasa por acá.
  reported(sample: SampleOutputDTO): SampleOutputDTO {
    const c = sample.correction;
    if (!c || c.status !== "corrected" || c.applied.length === 0) return sample;

    const extra = { ...sample.extra };
    let { ibp, fbp } = sample;
    for (const a of c.applied) {
      extra[a.analyte] = a.corrected;
      // el punto inicial y el final también viajan sueltos, fuera de extra
      if (a.analyte.toUpperCase() === "IBP" && ibp !== null) ibp = Number(a.corrected);
      if (a.analyte.toUpperCase() === "FBP" && fbp !== null) fbp = Number(a.corrected);
    }
    return { ...sample, extra, ibp, fbp };
  },

  isHeld(sample: SampleOutputDTO): boolean {
    return sample.correction?.status === "held";
  },

  // cómo se le dice a cada estado
  statusLabel(status: CorrectionStatus): string {
    switch (status) {
      case "held":
        return "Retenida";
      case "excluded":
        return "No es un ensayo";
      default:
        return "Corregida";
    }
  },

  // la regla que se usó, escrita: "× 1,01" o "× 1,02 − 0,5"
  ruleText(a: AppliedCorrectionDTO): string {
    const factor = `× ${a.slope}`;
    if (a.intercept === 0) return factor;
    return `${factor} ${a.intercept < 0 ? "−" : "+"} ${Math.abs(a.intercept)}`;
  },

  // una línea que resume lo que pasó, para una tabla
  summary(c: SampleCorrectionDTO): string {
    if (c.status !== "corrected") return c.reason ?? "";
    if (c.applied.length === 0) return "sin valores que corregir";
    return c.applied.map((a) => `${a.analyte} ${a.original} → ${a.corrected}`).join(" · ");
  },
};
