// PANTALLA DE CORRECCIONES: las reglas con las que se corrigen los valores de un tipo
// de equipo antes de mandarlos al LIMS. Cada analito lleva un factor que depende del
// punto de muestreo (el tanque o la línea de donde salió la muestra).
//
// Esta pantalla es "la receta": pide y guarda. Las tarjetas están en
// components/corrections y la lógica de la grilla en domain/entities/CorrectionGrid.
import { useEffect, useMemo, useState } from "react";
import { corrections as repo } from "@/adapters/ui/services";
import { useInstrumentTypes } from "@/adapters/ui/instrumentTypes";
import { errorText, isAbort } from "@/adapters/ui/useLoad";
import { useViewState } from "@/adapters/ui/viewState";
import { formatDateTime } from "@/adapters/ui/dates";
import { CorrectionGrid, type CorrectionDraft } from "@/domain/entities/CorrectionGrid";
import type { CorrectionPreviewDTO, CorrectionRuleSetDTO } from "@/domain/outputDTO/CorrectionOutputDTO";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { inputStyle } from "@/presentation/components/common/FormControls";
import { FactorsCard } from "@/presentation/components/corrections/FactorsCard";
import { GeneralCard } from "@/presentation/components/corrections/GeneralCard";
import { HistoryCard } from "@/presentation/components/corrections/HistoryCard";
import { PointsCard } from "@/presentation/components/corrections/PointsCard";
import { PreviewCard } from "@/presentation/components/corrections/PreviewCard";
import { primaryBtn, secondaryBtn } from "@/presentation/components/corrections/styles";

// lo editado y todavía no guardado, para que no se pierda al ir a otra pantalla
interface Unsaved {
  analyzerType: string;
  draft: CorrectionDraft;
}

export function CorrectionsView() {
  const types = useInstrumentTypes();
  const typeNames = useMemo(() => Object.keys(types).sort(), [types]);

  const [analyzerType, setAnalyzerType] = useViewState<string | null>("corrections.type", null);
  const [unsaved, setUnsaved] = useViewState<Unsaved | null>("corrections.unsaved", null);

  // qué tipos de equipo ya tienen reglas, para marcarlos en la lista
  const [withRules, setWithRules] = useState<Record<string, boolean>>({});
  const [draft, setDraft] = useState<CorrectionDraft | null>(null);
  // el borrador tal como está guardado, para saber si hay cambios
  const [savedText, setSavedText] = useState("");
  const [history, setHistory] = useState<CorrectionRuleSetDTO[]>([]);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);

  const [saving, setSaving] = useState(false);
  const [problems, setProblems] = useState<string[]>([]);
  const [notice, setNotice] = useState<string | null>(null);

  const [preview, setPreview] = useState<CorrectionPreviewDTO | null>(null);
  const [previewOf, setPreviewOf] = useState("");
  const [previewing, setPreviewing] = useState(false);

  // qué tipos tienen reglas. Con eso se elige con cuál arrancar: el que ya tiene.
  useEffect(() => {
    const controller = new AbortController();
    repo
      .listCurrent(controller.signal)
      .then((list) => {
        setWithRules(Object.fromEntries(list.map((r) => [r.analyzerType, r.enabled])));
        // sin elección previa, se arranca con un tipo que ya tenga reglas
        if (analyzerType === null && list[0]) setAnalyzerType(list[0].analyzerType);
      })
      .catch((e: unknown) => {
        if (!isAbort(e)) setLoadError(errorText(e));
      });
    return () => controller.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [attempt]);

  // sin reglas en ningún tipo: se arranca con el primero de la lista
  const selected = analyzerType ?? typeNames[0] ?? null;

  // las reglas y el historial del tipo elegido
  useEffect(() => {
    if (!selected) return;
    const controller = new AbortController();
    setDraft(null);
    setPreview(null);
    setProblems([]);
    setNotice(null);
    Promise.all([repo.get(selected, controller.signal), repo.history(selected, controller.signal)])
      .then(([rules, versions]) => {
        if (controller.signal.aborted) return;
        const stored = rules ? CorrectionGrid.fromRuleSet(rules) : CorrectionGrid.empty(selected);
        setSavedText(JSON.stringify(stored));
        setHistory(versions);
        // si quedaron cambios sin guardar de este tipo de una visita anterior, se conservan
        setDraft(unsaved && unsaved.analyzerType === selected ? unsaved.draft : stored);
        setLoadError(null);
      })
      .catch((e: unknown) => {
        if (!controller.signal.aborted && !isAbort(e)) setLoadError(errorText(e));
      });
    return () => controller.abort();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selected, attempt]);

  const draftText = draft ? JSON.stringify(draft) : "";
  const dirty = draft !== null && draftText !== savedText;

  // lo editado se guarda fuera de la pantalla mientras no esté guardado
  useEffect(() => {
    if (!draft || !selected) return;
    setUnsaved(dirty ? { analyzerType: selected, draft } : null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [draftText, dirty]);

  // aviso del navegador al cerrar o recargar la página con cambios sin guardar
  useEffect(() => {
    if (!dirty) return;
    const warn = (e: BeforeUnloadEvent) => e.preventDefault();
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);

  const change = (next: CorrectionDraft) => {
    setDraft(next);
    setNotice(null);
    setProblems([]);
  };

  const save = async () => {
    if (!draft || !selected) return;
    const found = CorrectionGrid.problems(draft);
    if (found.length > 0) {
      setProblems(found);
      return;
    }
    setSaving(true);
    setProblems([]);
    try {
      const saved = await repo.save(selected, CorrectionGrid.toRuleSet(draft));
      const stored = CorrectionGrid.fromRuleSet(saved);
      setDraft(stored);
      setSavedText(JSON.stringify(stored));
      setHistory(await repo.history(selected));
      setWithRules((w) => ({ ...w, [selected]: saved.enabled }));
      setNotice(`Guardado como versión ${saved.version}.`);
    } catch (e) {
      // lo editado queda en pantalla para corregir y volver a guardar. El backend
      // manda un motivo por cada problema, separados por punto y coma.
      setProblems(errorText(e).split("; "));
    } finally {
      setSaving(false);
    }
  };

  const discard = () => {
    setUnsaved(null);
    setAttempt((n) => n + 1);
  };

  const runPreview = async () => {
    if (!draft || !selected) return;
    const found = CorrectionGrid.problems(draft);
    if (found.length > 0) {
      setProblems(found);
      return;
    }
    setPreviewing(true);
    try {
      setPreview(await repo.preview(selected, CorrectionGrid.toRuleSet(draft)));
      setPreviewOf(draftText);
    } catch (e) {
      setProblems([`No se pudo calcular la vista previa: ${errorText(e)}`]);
    } finally {
      setPreviewing(false);
    }
  };

  const selectType = (next: string) => {
    if (dirty && !window.confirm("Hay cambios sin guardar en estas reglas. ¿Cambiar de tipo de equipo y perderlos?")) return;
    setUnsaved(null);
    setAnalyzerType(next);
  };

  if (!selected) {
    return loadError ? (
      <ErrorNotice message={`No se pudieron cargar las reglas de corrección: ${loadError}`} onRetry={() => setAttempt((n) => n + 1)} />
    ) : (
      <div style={{ color: "var(--fg-muted)", fontSize: 12 }}>Cargando…</div>
    );
  }

  const type = types[selected];
  const status = dirty
    ? "Cambios sin guardar"
    : draft && draft.version > 0
      ? `Versión ${draft.version}, guardada el ${formatDateTime(draft.savedAt)}`
      : "Sin reglas guardadas";

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16 }}>
      <header style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between", gap: 16 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Correcciones</h1>
          <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12, maxWidth: 720 }}>
            Hay equipos cuyos valores no pueden ir al LIMS como salen. Acá se carga, por analito y por punto de
            muestreo, el factor con el que se corrige cada uno. El valor que mandó el equipo no se pierde: queda
            guardado al lado del corregido.
          </p>
        </div>
        <div style={{ display: "flex", gap: 8, alignItems: "center", flexShrink: 0 }}>
          <span role="status" style={{ fontSize: 11, color: dirty ? "var(--amber)" : "var(--fg-muted)" }}>
            {notice ?? status}
          </span>
          {dirty && (
            <button type="button" onClick={discard} disabled={saving} style={secondaryBtn}>
              Descartar
            </button>
          )}
          <button type="button" onClick={save} disabled={saving || !dirty} style={{ ...primaryBtn, cursor: saving ? "wait" : undefined }}>
            {saving ? "Guardando..." : "Guardar reglas"}
          </button>
        </div>
      </header>

      <div style={{ display: "flex", gap: 10, alignItems: "center", fontSize: 12 }}>
        <label htmlFor="correction-type" style={{ color: "var(--fg-muted)" }}>
          Tipo de equipo
        </label>
        <select id="correction-type" value={selected} onChange={(e) => selectType(e.currentTarget.value)} style={{ ...inputStyle, width: 260 }}>
          {/* un tipo con reglas guardadas cuyo plugin ya no está igual tiene que poder verse */}
          {[...new Set([...typeNames, ...Object.keys(withRules), selected])].sort().map((name) => (
            <option key={name} value={name}>
              {types[name]?.displayName ?? name}
              {name in withRules ? (withRules[name] ? " — corrección activa" : " — reglas apagadas") : ""}
            </option>
          ))}
        </select>
      </div>

      {loadError && (
        <ErrorNotice message={`No se pudieron cargar las reglas de corrección: ${loadError}`} onRetry={() => setAttempt((n) => n + 1)} />
      )}
      {problems.length > 0 && (
        <div
          role="alert"
          style={{
            border: "1px solid var(--amber)",
            borderRadius: "var(--radius-sm)",
            padding: "10px 12px",
            fontSize: 12,
            color: "var(--amber)",
          }}
        >
          <strong>Estas reglas no se pueden guardar todavía:</strong>
          <ul style={{ margin: "6px 0 0", paddingLeft: 18 }}>
            {problems.map((p) => (
              <li key={p}>{p}</li>
            ))}
          </ul>
        </div>
      )}

      {draft === null ? (
        !loadError && <div style={{ color: "var(--fg-muted)", fontSize: 12 }}>Cargando…</div>
      ) : (
        <>
          <GeneralCard draft={draft} type={type} onChange={(patch) => change({ ...draft, ...patch })} />
          <PointsCard
            draft={draft}
            onAdd={() => change(CorrectionGrid.addPoint(draft))}
            onChange={(key, patch) => change(CorrectionGrid.setPoint(draft, key, patch))}
            onRemove={(key) => change(CorrectionGrid.removePoint(draft, key))}
          />
          <FactorsCard
            draft={draft}
            type={type}
            onCell={(analyte, key, patch) => change(CorrectionGrid.setCell(draft, analyte, key, patch))}
            onFillRow={(analyte, key) => change(CorrectionGrid.fillRow(draft, analyte, key))}
            onDecimals={(analyte, decimals) => change(CorrectionGrid.setRowDecimals(draft, analyte, decimals))}
            onAddRow={(analyte) => change(CorrectionGrid.addRow(draft, analyte))}
            onRemoveRow={(analyte) => change(CorrectionGrid.removeRow(draft, analyte))}
          />
          <PreviewCard preview={preview} loading={previewing} stale={preview !== null && previewOf !== draftText} onRun={runPreview} />
          <HistoryCard history={history} onLoad={(version) => change({ ...CorrectionGrid.fromRuleSet(version), version: draft.version, savedAt: draft.savedAt })} />
        </>
      )}
    </div>
  );
}
