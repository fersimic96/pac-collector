import { useEffect, useState } from "react";
import { events, samples as repo } from "@/adapters/ui/services";
import { useViewState } from "@/adapters/ui/viewState";
import { useDebounced, useLoad } from "@/adapters/ui/useLoad";
import { nextSort, type SortState } from "@/adapters/ui/sorting";
import type { SampleFiltersInputDTO as SampleFilters, SampleSortKey } from "@/application/inputDTO/SampleFiltersInputDTO";
import { ErrorNotice } from "@/presentation/components/common/Feedback";
import { Empty } from "@/presentation/components/samples/Empty";
import { FilterBar } from "@/presentation/components/samples/FilterBar";
import { Pagination } from "@/presentation/components/samples/Pagination";
import { SampleDetailPanel } from "@/presentation/components/samples/SampleDetailPanel";
import { SampleTable } from "@/presentation/components/samples/SampleTable";

const PAGE_SIZE = 50;

// cuánto se espera después de la última tecla antes de buscar
const FILTER_DELAY_MS = 350;

// de fábrica: lo más nuevo arriba
const DEFAULT_SORT: SortState = { key: "received", descending: true };

export function SamplesView() {
  // filtros, orden, página y muestra elegida se guardan fuera de la pantalla: al ir a
  // otra pantalla y volver, siguen como se dejaron
  const [offset, setOffset] = useViewState("samples.offset", 0);
  const [filters, setFilters] = useViewState<SampleFilters>("samples.filters", {});
  const [sort, setSort] = useViewState<SortState>("samples.sort", DEFAULT_SORT);
  const [selectedUuid, setSelectedUuid] = useViewState<string | null>("samples.selectedUuid", null);

  // lo que se está escribiendo. Recién pasa a "filters" (y sale el pedido) cuando
  // se deja de escribir: antes salía un pedido por cada tecla.
  const [typed, setTyped] = useState({ serial: filters.serial ?? "", operator: filters.operator ?? "" });
  const settled = useDebounced(typed, FILTER_DELAY_MS);
  useEffect(() => {
    const serial = settled.serial.trim() || null;
    const operator = settled.operator.trim() || null;
    if (serial === (filters.serial ?? null) && operator === (filters.operator ?? null)) return;
    setOffset(0);
    setFilters({ ...filters, serial, operator });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settled]);

  // si sale un pedido nuevo, el anterior se cancela (useLoad)
  const { data: page, error, loading, reload } = useLoad(
    (signal) =>
      repo.listPaginated(
        { ...filters, sortBy: sort.key as SampleSortKey, descending: sort.descending },
        offset,
        PAGE_SIZE,
        signal,
      ),
    [filters, offset, sort],
  );

  useEffect(() => {
    return events.subscribe((e) => {
      // una muestra nueva solo cambia lo que se ve si se está en la primera página
      if (e.type === "sample_received" && offset === 0) reload();
      // una muestra que el equipo reenvió con datos distintos puede estar en cualquier página
      if (e.type === "sample_updated") reload();
    });
  }, [offset, reload]);

  const total = page?.total ?? 0;
  const items = page?.items ?? [];
  const filtering = Boolean(filters.serial || filters.operator || filters.correctionStatus);

  return (
    <div style={{ display: "flex", flexDirection: "column", gap: 16, height: "100%" }}>
      <header style={{ display: "flex", alignItems: "baseline", justifyContent: "space-between" }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 22, fontWeight: 600 }}>Muestras</h1>
          <p style={{ margin: "4px 0 0", color: "var(--fg-muted)", fontSize: 12 }} aria-live="polite">
            {total} {total === 1 ? "muestra" : "muestras"} · página {Math.floor(offset / PAGE_SIZE) + 1}
            {loading ? " · buscando…" : ""}
          </p>
        </div>
        <FilterBar
          typed={typed}
          onChange={setTyped}
          correction={filters.correctionStatus ?? null}
          onCorrection={(correctionStatus) => {
            setOffset(0);
            setFilters({ ...filters, correctionStatus });
          }}
        />
      </header>

      {error && <ErrorNotice message={`No se pudieron cargar las muestras: ${error}`} onRetry={reload} />}

      <div
        style={{
          display: "grid",
          gridTemplateColumns: selectedUuid ? "1fr 420px" : "1fr",
          gap: 16,
          flex: 1,
          minHeight: 0,
        }}
      >
        <div
          style={{
            background: "var(--bg-elev-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--radius)",
            overflow: "hidden",
            display: "flex",
            flexDirection: "column",
          }}
        >
          {page === null ? (
            <Empty text={error ? "No hay datos para mostrar" : "Cargando…"} />
          ) : items.length === 0 ? (
            filtering ? (
              <Empty
                text="Ninguna muestra coincide con el filtro"
                hint={
                  filters.correctionStatus === "held"
                    ? "No hay muestras retenidas por la corrección."
                    : "El filtro busca en cualquier parte del número de serie o del operador."
                }
              />
            ) : (
              <Empty text="Sin muestras todavía" hint="Cuando llegue una corrida del equipo va a aparecer acá." />
            )
          ) : (
            <SampleTable
              items={items}
              selectedUuid={selectedUuid}
              onSelect={setSelectedUuid}
              sort={sort}
              onSort={(key) => {
                setOffset(0);
                setSort(nextSort(sort, key));
              }}
            />
          )}
          <Pagination offset={offset} limit={PAGE_SIZE} total={total} onChange={setOffset} />
        </div>

        {selectedUuid && <SampleDetailPanel uuid={selectedUuid} onClose={() => setSelectedUuid(null)} onChanged={reload} />}
      </div>
    </div>
  );
}
