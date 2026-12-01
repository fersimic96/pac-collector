// Pantalla de Análisis: lo que se muestra para los equipos de dos valores.
import type { SampleOutputDTO } from "@/domain/outputDTO/SampleOutputDTO";
import { Empty } from "@/presentation/components/analysis/Empty";

export function DualAxisStub({ samples }: { samples: SampleOutputDTO[] }) {
  return (
    <Empty
      text="Todavía no hay gráfico para este tipo de equipo"
      hint={`Elegiste ${samples.length} muestra${samples.length === 1 ? "" : "s"}. Los valores de cada una se ven en el detalle, en la pantalla Muestras.`}
    />
  );
}
