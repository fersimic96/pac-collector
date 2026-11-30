import type { ICorrectionRepository } from "@/application/ports/ICorrectionRepository";
import type { CorrectionPreviewDTO, CorrectionRuleSetDTO, SampleCorrectionDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import { ApiError, request, seg } from "@/infrastructure/api/httpClient";

export class CorrectionRepositoryImpl implements ICorrectionRepository {
  async listCurrent(signal?: AbortSignal): Promise<CorrectionRuleSetDTO[]> {
    const list = await request<CorrectionRuleSetDTO[]>("GET", "/api/corrections", undefined, { signal });
    return (list ?? []).map((r) => this._toOutputDTO(r));
  }

  async get(analyzerType: string, signal?: AbortSignal): Promise<CorrectionRuleSetDTO | null> {
    try {
      return this._toOutputDTO(await request<CorrectionRuleSetDTO>("GET", `/api/corrections/${seg(analyzerType)}`, undefined, { signal }));
    } catch (e) {
      // "ese tipo no tiene reglas" no es un error: es una respuesta
      if (e instanceof ApiError && e.isNotFound) return null;
      throw e;
    }
  }

  async history(analyzerType: string, signal?: AbortSignal): Promise<CorrectionRuleSetDTO[]> {
    const list = await request<CorrectionRuleSetDTO[]>("GET", `/api/corrections/${seg(analyzerType)}/history`, undefined, { signal });
    return (list ?? []).map((r) => this._toOutputDTO(r));
  }

  async save(analyzerType: string, rules: CorrectionRuleSetDTO): Promise<CorrectionRuleSetDTO> {
    return this._toOutputDTO(await request<CorrectionRuleSetDTO>("PUT", `/api/corrections/${seg(analyzerType)}`, rules));
  }

  async preview(analyzerType: string, rules: CorrectionRuleSetDTO, limit = 20): Promise<CorrectionPreviewDTO> {
    const raw = await request<CorrectionPreviewDTO>("POST", `/api/corrections/${seg(analyzerType)}/preview?limit=${limit}`, rules);
    return {
      problems: raw.problems ?? [],
      samples: (raw.samples ?? []).map((s) => ({ ...s, result: toSampleCorrection(s.result)! })),
    };
  }

  // único punto de conversión de las reglas que manda el backend: las listas y
  // diccionarios nunca quedan en undefined
  private _toOutputDTO(raw: CorrectionRuleSetDTO): CorrectionRuleSetDTO {
    return {
      ...raw,
      samplePoint: {
        field: raw.samplePoint?.field ?? "sampleIdentifier",
        points: (raw.samplePoint?.points ?? []).map((p) => ({ id: p.id, names: p.names ?? [] })),
        groups: raw.samplePoint?.groups ?? {},
      },
      rules: (raw.rules ?? []).map((r) => ({ ...r, points: r.points ?? [], intercept: r.intercept ?? 0, decimals: r.decimals ?? null })),
      ignoreSampleIds: raw.ignoreSampleIds ?? [],
      whenAnalyteHasNoRule: raw.whenAnalyteHasNoRule === "passThrough" ? "passThrough" : "hold",
      version: raw.version ?? 0,
      savedAt: raw.savedAt ?? null,
    };
  }
}

// la corrección de una muestra, tal como la manda el backend. La usa también el
// repositorio de muestras, que es quien trae cada muestra con su corrección.
export function toSampleCorrection(raw: SampleCorrectionDTO | null | undefined): SampleCorrectionDTO | null {
  if (!raw) return null;
  return { ...raw, applied: raw.applied ?? [], reason: raw.reason ?? null, samplePoint: raw.samplePoint ?? null, samplePointText: raw.samplePointText ?? null };
}
