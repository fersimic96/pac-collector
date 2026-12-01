import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";

export interface IPluginRepository {
  listAll(): Promise<PluginOutputDTO[]>;
  setEnabled(id: string, enabled: boolean): Promise<void>;
  // cómo se muestran las muestras de cada tipo de equipo
  listInstrumentTypes(): Promise<InstrumentTypeOutputDTO[]>;
}
