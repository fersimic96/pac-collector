import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";

export interface IPluginRepository {
  listAll(): Promise<PluginOutputDTO[]>;
  setEnabled(id: string, enabled: boolean): Promise<void>;
}
