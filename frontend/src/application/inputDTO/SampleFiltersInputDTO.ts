// filtros para buscar muestras. Lo que no se manda (o va en null) no filtra.
export interface SampleFiltersInputDTO {
  serial?: string | null;
  program?: string | null;
  operator?: string | null;
  from?: string | null;
  to?: string | null;
}
