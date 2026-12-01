// Pantalla de Correcciones: si la corrección está activa, de qué dato sale el punto de
// muestreo y qué hacer en los casos dudosos.
import type { CorrectionDraft } from "@/domain/entities/CorrectionGrid";
import { SAMPLE_IDENTIFIER_FIELD } from "@/domain/entities/CorrectionGrid";
import type { InstrumentTypeOutputDTO } from "@/domain/outputDTO/InstrumentTypeOutputDTO";
import { Card, Hint, Row, RowInput, RowSelect, Switch, inputStyle } from "@/presentation/components/common/FormControls";

export function GeneralCard({
  draft,
  type,
  onChange,
}: {
  draft: CorrectionDraft;
  type: InstrumentTypeOutputDTO | undefined;
  onChange: (patch: Partial<CorrectionDraft>) => void;
}) {
  const fields = Object.entries(type?.fields ?? {});
  // si las reglas nombran un dato que el tipo de equipo ya no describe, igual se lo muestra
  const known = draft.samplePointField === SAMPLE_IDENTIFIER_FIELD || fields.some(([key]) => key === draft.samplePointField);
  return (
    <Card title="General">
      <Row label="Corrección activa">
        <Switch checked={draft.enabled} onChange={(v) => onChange({ enabled: v })} />
        <Hint>
          {draft.enabled
            ? "Al guardar, se aplica a las muestras de este tipo de equipo que lleguen desde ese momento."
            : "Apagada: las muestras de este tipo de equipo salen como llegan, sin corregir."}
        </Hint>
      </Row>
      <Row label="El punto de muestreo sale de">
        <RowSelect
          value={draft.samplePointField}
          onChange={(e) => onChange({ samplePointField: e.currentTarget.value })}
          style={{ ...inputStyle, width: 260 }}
        >
          <option value={SAMPLE_IDENTIFIER_FIELD}>El identificador de la muestra</option>
          {fields.map(([key, field]) => (
            <option key={key} value={key}>
              {field.label} ({key})
            </option>
          ))}
          {!known && <option value={draft.samplePointField}>{draft.samplePointField}</option>}
        </RowSelect>
        <Hint>Es el dato que el operador carga en el equipo con el tanque o la línea.</Hint>
      </Row>
      <Row label="Si un analito no tiene factor para el punto">
        <RowSelect
          value={draft.whenAnalyteHasNoRule}
          onChange={(e) => onChange({ whenAnalyteHasNoRule: e.currentTarget.value === "passThrough" ? "passThrough" : "hold" })}
          style={{ ...inputStyle, width: 260 }}
        >
          <option value="hold">Retener la muestra</option>
          <option value="passThrough">Dejar ese valor como llegó</option>
        </RowSelect>
        <Hint>Vale para los analitos que llevan corrección en algún otro punto.</Hint>
      </Row>
      <Row label="Identificadores que no son ensayos">
        <RowInput
          value={draft.ignoreSampleIds}
          onChange={(e) => onChange({ ignoreSampleIds: e.currentTarget.value })}
          placeholder="TestSampleID"
          style={{ ...inputStyle, width: 260 }}
        />
        <Hint>Separados por coma. Esas muestras se guardan, pero no se corrigen ni se exportan.</Hint>
      </Row>
    </Card>
  );
}
