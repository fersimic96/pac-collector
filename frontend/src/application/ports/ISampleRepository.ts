import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import type { SampleFiltersInputDTO } from "@/application/inputDTO/SampleFiltersInputDTO";

export interface SamplePage {
  items: SampleOutputDTO[];
  total: number;
  offset: number;
  limit: number;
}

export interface ISampleRepository {
  listPaginated(filters: SampleFiltersInputDTO, offset: number, limit: number): Promise<SamplePage>;
  // null si no existe una muestra con ese identificador
  getByUuid(uuid: string): Promise<SampleOutputDTO | null>;
}
