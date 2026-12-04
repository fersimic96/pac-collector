import type { InstrumentOutputDTO, SaveInstrumentInputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import type { HotFolderFormat } from "@/domain/outputDTO/AppConfigOutputDTO";

// cambio sobre la ruta de exportación de un equipo.
// En cada campo: undefined = no tocar lo que había; null o "" = borrarlo.
export interface InstrumentRouteChange {
  hotFolderFormat?: HotFolderFormat | null;
  hotFolderDir?: string | null;
  alias?: string | null;
}

// Cómo terminó guardar la salida de un equipo.
//   saved: true  -> quedó guardada. "warnings" trae lo que conviene revisar de la carpeta
//                   (no existía, queda adentro del contenedor de Docker).
//   saved: false -> el backend no la guardó, y "reasons" dice por qué (por ejemplo, una
//                   carpeta de Windows cuando el programa corre en Docker).
// Un rechazo es una respuesta, no un error: los errores (sin conexión, falla del backend)
// se siguen lanzando como excepción.
export type RouteSaveResult = { saved: true; warnings: string[] } | { saved: false; reasons: string[] };

export interface IInstrumentRepository {
  listAll(): Promise<InstrumentOutputDTO[]>;
  updateAlias(serial: string, alias: string | null): Promise<void>;
  // da de alta un equipo a mano, o cambia sus datos de catálogo
  save(serial: string, data: SaveInstrumentInputDTO): Promise<InstrumentOutputDTO>;
  setRoute(serial: string, change: InstrumentRouteChange): Promise<RouteSaveResult>;
}
