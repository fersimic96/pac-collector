import type { ISampleRepository, SamplePage } from "@/application/ports/ISampleRepository";
import type { SampleFiltersInputDTO } from "@/application/inputDTO/SampleFiltersInputDTO";
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { ApiError, request, seg } from "@/infrastructure/api/httpClient";
import { toSampleCorrection } from "@/infrastructure/repositories/CorrectionRepositoryImpl";

export class SampleRepositoryImpl implements ISampleRepository {
  async listPaginated(filters: SampleFiltersInputDTO, offset: number, limit: number, signal?: AbortSignal): Promise<SamplePage> {
    const page = await request<SamplePage>("POST", "/api/samples/search", {
      analyzerType: filters.analyzerType || null,
      sortBy: filters.sortBy ?? null,
      descending: filters.descending ?? true,
      serial: filters.serial || null,
      program: filters.program || null,
      operator: filters.operator || null,
      from: filters.from || null,
      to: filters.to || null,
      correctionStatus: filters.correctionStatus || null,
      offset,
      limit,
    }, { signal });
    return { ...page, items: (page.items ?? []).map((s) => this._toOutputDTO(s)) };
  }

  async getByUuid(uuid: string, signal?: AbortSignal): Promise<SampleOutputDTO | null> {
    try {
      return this._toOutputDTO(await request<SampleOutputDTO>("GET", `/api/samples/${seg(uuid)}`, undefined, { signal }));
    } catch (e) {
      // "no existe" no es un error: es una respuesta. Cualquier otra falla sí se propaga.
      if (e instanceof ApiError && e.isNotFound) return null;
      throw e;
    }
  }

  async assignSamplePoint(uuid: string, pointId: string | null): Promise<SampleOutputDTO> {
    return this._toOutputDTO(await request<SampleOutputDTO>("POST", `/api/samples/${seg(uuid)}/sample-point`, { pointId }));
  }

  // único punto donde la respuesta del backend se convierte en lo que usan las
  // pantallas: las listas y diccionarios nunca quedan en undefined
  private _toOutputDTO(raw: SampleOutputDTO): SampleOutputDTO {
    return { ...raw, curve: raw.curve ?? [], extra: raw.extra ?? {}, warnings: raw.warnings ?? [], units: raw.units ?? {}, correction: toSampleCorrection(raw.correction) };
  }
}
