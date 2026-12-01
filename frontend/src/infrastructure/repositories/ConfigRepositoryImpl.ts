import type { IConfigRepository } from "@/application/ports/IConfigRepository";
import type { AppConfigDTO } from "@/domain/outputDTO/AppConfigOutputDTO";
import { request } from "@/infrastructure/api/httpClient";

export class ConfigRepositoryImpl implements IConfigRepository {
  async load(): Promise<AppConfigDTO> {
    return this._toOutputDTO(await request<AppConfigDTO>("GET", "/api/config"));
  }

  async save(config: AppConfigDTO): Promise<void> {
    await request<void>("POST", "/api/config", config);
  }

  // único punto de conversión de la respuesta del backend: los dos diccionarios
  // nunca quedan en undefined
  private _toOutputDTO(raw: AppConfigDTO): AppConfigDTO {
    return {
      ...raw,
      general: { ...raw.general, printExtraPorts: raw.general?.printExtraPorts ?? [] },
      instruments: raw.instruments ?? {},
      instrumentRoutes: raw.instrumentRoutes ?? {},
    };
  }
}
