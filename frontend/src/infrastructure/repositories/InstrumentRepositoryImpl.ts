import type { IInstrumentRepository, InstrumentRouteChange } from "@/application/ports/IInstrumentRepository";
import type { InstrumentOutputDTO, SaveInstrumentInputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { request, seg } from "@/infrastructure/api/httpClient";

export class InstrumentRepositoryImpl implements IInstrumentRepository {
  async listAll(): Promise<InstrumentOutputDTO[]> {
    const list = await request<InstrumentOutputDTO[]>("GET", "/api/instruments");
    return list.map((i) => this._toOutputDTO(i));
  }

  async updateAlias(serial: string, alias: string | null): Promise<void> {
    await request<void>("PATCH", `/api/instruments/${seg(serial)}/alias`, { alias });
  }

  async save(serial: string, data: SaveInstrumentInputDTO): Promise<InstrumentOutputDTO> {
    return this._toOutputDTO(await request<InstrumentOutputDTO>("PUT", `/api/instruments/${seg(serial)}`, data));
  }

  async setRoute(serial: string, change: InstrumentRouteChange): Promise<void> {
    // el backend entiende: campo ausente = no tocar; texto vacío = borrar
    const clear = (v: string | null | undefined) => (v === undefined ? undefined : (v ?? ""));
    await request<void>("PATCH", `/api/instruments/${seg(serial)}/route`, {
      hotFolderFormat: clear(change.hotFolderFormat),
      hotFolderDir: clear(change.hotFolderDir),
      alias: clear(change.alias),
    });
  }

  // único punto de conversión de la respuesta del backend
  private _toOutputDTO(raw: InstrumentOutputDTO): InstrumentOutputDTO {
    return {
      ...raw,
      connection: raw.connection ?? "lims_ethernet",
      notes: raw.notes ?? null,
      pollPort: raw.pollPort ?? 8825,
      pollIntervalMs: raw.pollIntervalMs ?? 1000,
      pollReadResults: raw.pollReadResults === true,
      online: raw.online === true,
      addressUnavailable: raw.addressUnavailable === true,
      waitingForFolder: raw.waitingForFolder ?? 0,
    };
  }
}
