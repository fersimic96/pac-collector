

import type { SampleCorrectionDTO } from "@/domain/outputDTO/CorrectionOutputDTO";

export interface CurvePointDTO {
  pctRecovered: number;
  temperatureC: number;
}

export interface SampleOutputDTO {
  uuid: string;
  serial: string;
  analyzerType: string;
  sampleIdentifier: string;
  operator: string | null;
  program: string | null;
  startAt: string | null; 
  endAt: string | null;
  ibp: number | null;
  fbp: number | null;
  residue: number | null;
  recovery: number | null;
  fbpVolume: number | null;
  endOfTest: boolean | null;
  alarmBitmask: number | null;
  curve: CurvePointDTO[];
  extra: Record<string, string>;
  sourceIp: string | null;
  receivedAt: string; 
  // cosas del mensaje que el backend no pudo leer bien (un valor que no es número, un punto de la curva descartado)
  warnings: string[];
  // unidad que informó el equipo, por clave de resultado. Solo lo que el equipo dijo.
  units: Record<string, string>;
  // Lo que hicieron las reglas de corrección; null (o ausente) si su tipo de equipo no
  // tiene reglas. Los valores de "extra" son SIEMPRE los que mandó el equipo: los
  // corregidos están acá adentro. Para mostrar lo que se informa, Correction.reported().
  correction?: SampleCorrectionDTO | null;
}
