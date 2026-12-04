import type { IPluginRepository } from "@/application/ports/IPluginRepository";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import type { PluginOutputDTO } from "@/domain/outputDTO/PluginOutputDTO";
import { request, seg } from "@/infrastructure/api/httpClient";

export class PluginRepositoryImpl implements IPluginRepository {
  async listAll(): Promise<PluginOutputDTO[]> {
    const list = await request<PluginOutputDTO[]>("GET", "/api/plugins");
    return list.map((p) => this._toOutputDTO(p));
  }

  async setEnabled(id: string, enabled: boolean): Promise<void> {
    await request<void>("PATCH", `/api/plugins/${seg(id)}/enabled`, { enabled });
  }

  async listInstrumentTypes(): Promise<InstrumentTypeOutputDTO[]> {
    const list = await request<InstrumentTypeOutputDTO[]>("GET", "/api/instrument-types");
    return list.map((t) => ({ ...t, primaryKeys: t.primaryKeys ?? [], fields: t.fields ?? {} }));
  }

  // único punto de conversión de la respuesta del backend
  private _toOutputDTO(raw: PluginOutputDTO): PluginOutputDTO {
    return { ...raw, supportedTypes: raw.supportedTypes ?? [] };
  }
}
