import type { CorrectionStatus } from "@/domain/outputDTO/CorrectionOutputDTO";

// filtros para buscar muestras. Lo que no se manda (o va en null) no filtra.
// serial, program y operator buscan por "contiene", sin distinguir mayúsculas.
export interface SampleFiltersInputDTO {
  serial?: string | null;
  program?: string | null;
  operator?: string | null;
  from?: string | null;
  to?: string | null;
  // tipo de equipo, exacto
  analyzerType?: string | null;
  // por qué columna ordenar; sin valor, por fecha de llegada
  sortBy?: SampleSortKey | null;
  // false = de menor a mayor. Sin valor, de mayor a menor.
  descending?: boolean;
  // solo las muestras en ese estado de corrección ("held" = retenidas)
  correctionStatus?: CorrectionStatus | null;
}

export type SampleSortKey = "received" | "serial" | "type" | "sample" | "operator" | "program";
