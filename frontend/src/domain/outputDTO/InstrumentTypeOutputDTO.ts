// cómo se dibujan las muestras de un tipo de equipo
export type Visualization = "distillation" | "scalar" | "dual" | "composition" | "none";

export interface FieldDescriptionDTO {
  label: string;
  unit: string;
  group: string;
}

// La descripción de un tipo de equipo, tal como la entrega el backend. Es la
// única fuente de "qué resultado tiene cada equipo": las pantallas no lo saben
// por su cuenta.
export interface InstrumentTypeOutputDTO {
  analyzerType: string;
  displayName: string;
  visualization: Visualization;
  // nombres posibles del campo del resultado principal, en orden de preferencia
  primaryKeys: string[];
  primaryLabel: string;
  primaryUnit: string;
  fields: Record<string, FieldDescriptionDTO>;
}
