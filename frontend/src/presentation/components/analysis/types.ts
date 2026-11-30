// Pantalla de Análisis: una muestra elegida para comparar, con su color.
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";

// una muestra elegida, con el color que le tocó
export interface Picked {
  sample: SampleOutputDTO;
  color: string;
}
