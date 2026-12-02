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
}
