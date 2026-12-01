// La corrección de valores, tal como la entrega y la recibe el backend.
// Explicada en backend/documentacion/correccion-de-valores.md.

// en qué quedó una muestra después de pasar por las reglas
//   corrected = se reconoció el punto de muestreo y se calcularon los valores
//   held      = RETENIDA: se guardó, pero no se exporta hasta que alguien la revise
//   excluded  = no es un ensayo (el mensaje de prueba del equipo)
export type CorrectionStatus = "corrected" | "held" | "excluded";

// la corrección de un analito: lo que mandó el equipo, lo que quedó y la regla usada.
// original y corrected vienen como texto, ya con sus decimales.
export interface AppliedCorrectionDTO {
  analyte: string;
  original: string;
  corrected: string;
  slope: number;
  intercept: number;
  decimals: number;
}

export interface SampleCorrectionDTO {
  status: CorrectionStatus;
  // el punto de muestreo reconocido, o null
  samplePoint: string | null;
  // el texto donde se lo buscó, tal como lo escribió el operador
  samplePointText: string | null;
  // true si alguien lo asignó a mano desde la pantalla
  assignedByHand: boolean;
  ruleSetVersion: number;
  // por qué quedó retenida o excluida
  reason: string | null;
  applied: AppliedCorrectionDTO[];
}

// un punto de muestreo y las formas aceptadas de escribirlo
export interface SamplePointDTO {
  id: string;
  names: string[];
}

// corregido = valor × slope + intercept, con "decimals" decimales
// (null = los mismos que traía el valor del equipo)
export interface CorrectionRuleDTO {
  analyte: string;
  // identificadores de punto, o "@GRUPO"
  points: string[];
  slope: number;
  intercept: number;
  decimals: number | null;
}

export type MissingRulePolicy = "hold" | "passThrough";

// las reglas de un tipo de equipo
export interface CorrectionRuleSetDTO {
  analyzerType: string;
  enabled: boolean;
  samplePoint: {
    // "sampleIdentifier", o la clave de un dato adicional del mensaje
    field: string;
    points: SamplePointDTO[];
    groups: Record<string, string[]>;
  };
  rules: CorrectionRuleDTO[];
  // identificadores de muestra que no son ensayos
  ignoreSampleIds: string[];
  whenAnalyteHasNoRule: MissingRulePolicy;
  // los pone el backend al guardar. 0 = todavía no se guardaron nunca
  version: number;
  savedAt: string | null;
}

// qué harían unas reglas, sin guardarlas, con las últimas muestras de ese tipo
export interface CorrectionPreviewDTO {
  // problemas de las reglas; si hay alguno, no se pueden guardar
  problems: string[];
  samples: Array<{
    uuid: string;
    sampleIdentifier: string;
    receivedAt: string;
    result: SampleCorrectionDTO;
  }>;
}
