import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { SampleFiltersInputDTO } from "@/application/inputDTO/SampleFiltersInputDTO";

export interface SamplePage {
  items: SampleOutputDTO[];
  total: number;
  offset: number;
  limit: number;
}

export interface ISampleRepository {
  // signal permite cancelar el pedido si sale uno más nuevo
  listPaginated(filters: SampleFiltersInputDTO, offset: number, limit: number, signal?: AbortSignal): Promise<SamplePage>;
  // null si no existe una muestra con ese identificador
  getByUuid(uuid: string, signal?: AbortSignal): Promise<SampleOutputDTO | null>;

  // Revisa una muestra RETENIDA por la corrección: le asigna el punto de muestreo (o,
  // con null, la vuelve a pasar por las reglas de ahora). Si queda corregida, el
  // backend la exporta. Devuelve la muestra como quedó. Si no se puede (el punto no
  // existe, la muestra no está retenida) falla con el motivo.
  assignSamplePoint(uuid: string, pointId: string | null): Promise<SampleOutputDTO>;
}
