import type { InstrumentOutputDTO, SaveInstrumentInputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { HotFolderFormat } from "@/domain/outputDTO/AppConfigOutputDTO";

// cambio sobre la ruta de exportación de un equipo.
// En cada campo: undefined = no tocar lo que había; null o "" = borrarlo.
export interface InstrumentRouteChange {
  hotFolderFormat?: HotFolderFormat | null;
  hotFolderDir?: string | null;
  alias?: string | null;
}

export interface IInstrumentRepository {
  listAll(): Promise<InstrumentOutputDTO[]>;
  updateAlias(serial: string, alias: string | null): Promise<void>;
  // da de alta un equipo a mano, o cambia sus datos de catálogo
  save(serial: string, data: SaveInstrumentInputDTO): Promise<InstrumentOutputDTO>;
  setRoute(serial: string, change: InstrumentRouteChange): Promise<void>;
}
