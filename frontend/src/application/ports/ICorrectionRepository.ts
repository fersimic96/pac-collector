import type { CorrectionPreviewDTO, CorrectionRuleSetDTO } from "@/domain/outputDTO/CorrectionOutputDTO";

// las reglas de corrección de valores, por tipo de equipo
export interface ICorrectionRepository {
  // las reglas vigentes de todos los tipos de equipo que tienen
  listCurrent(signal?: AbortSignal): Promise<CorrectionRuleSetDTO[]>;

  // las de un tipo; null si todavía no tiene
  get(analyzerType: string, signal?: AbortSignal): Promise<CorrectionRuleSetDTO | null>;

  // todas las versiones, de la más nueva a la más vieja
  history(analyzerType: string, signal?: AbortSignal): Promise<CorrectionRuleSetDTO[]>;

  // Guarda las reglas como una versión nueva y devuelve lo guardado. Si las reglas
  // tienen problemas no guarda nada y falla con un error que los trae (ApiError.errors).
  save(analyzerType: string, rules: CorrectionRuleSetDTO): Promise<CorrectionRuleSetDTO>;

  // qué harían estas reglas, sin guardarlas, con las últimas muestras de ese tipo
  preview(analyzerType: string, rules: CorrectionRuleSetDTO, limit?: number): Promise<CorrectionPreviewDTO>;
}
