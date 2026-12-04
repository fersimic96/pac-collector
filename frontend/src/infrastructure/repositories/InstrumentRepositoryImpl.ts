import type { IInstrumentRepository, InstrumentRouteChange, RouteSaveResult } from "@/application/ports/IInstrumentRepository";
import type { InstrumentOutputDTO, SaveInstrumentInputDTO } from "@/domain/outputDTO/InstrumentOutputDTO";
import { ApiError, request, seg } from "@/infrastructure/api/httpClient";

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

  async setRoute(serial: string, change: InstrumentRouteChange): Promise<RouteSaveResult> {
    // el backend entiende: campo ausente = no tocar; texto vacío = borrar
    const clear = (v: string | null | undefined) => (v === undefined ? undefined : (v ?? ""));
    try {
      // sin avisos contesta sin cuerpo (204); con avisos, { warnings: [...] }
      const body = await request<{ warnings?: string[] } | undefined>("PATCH", `/api/instruments/${seg(serial)}/route`, {
        hotFolderFormat: clear(change.hotFolderFormat),
        hotFolderDir: clear(change.hotFolderDir),
        alias: clear(change.alias),
      });
      return { saved: true, warnings: body?.warnings ?? [] };
    } catch (e) {
      // 400 = el backend revisó lo que se mandó y no lo aceptó: es una respuesta, con sus motivos
      if (e instanceof ApiError && e.status === 400 && e.errors.length > 0) return { saved: false, reasons: e.errors };
      throw e;
    }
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
      pollAckResults: raw.pollAckResults === true,
      online: raw.online === true,
      addressUnavailable: raw.addressUnavailable === true,
      waitingForFolder: raw.waitingForFolder ?? 0,
    };
  }
}
