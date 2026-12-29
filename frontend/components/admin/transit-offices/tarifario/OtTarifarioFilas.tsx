"use client";

import { useId, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import type { OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { COLUMNAS_TARIFARIO, recuentoFilas } from "./columnas-tarifario";

const COLUMNAS: DataTableColumn<OtTariffRow>[] = COLUMNAS_TARIFARIO.map((c) => ({
  key: c.id,
  header: c.encabezado,
  render: c.celda,
  align: c.alineacion,
}));

/** Tarifario vigente del año: las 21 columnas de la plantilla, en el orden del servidor (HU #15295 §7). */
export function OtTarifarioFilas({
  anio,
  status,
  filas,
  onReintentar,
  onSubirExcel,
  tituloRef,
}: {
  anio: number;
  status: Exclude<UiStatus, "empty">;
  filas: OtTariffRow[];
  onReintentar: () => void;
  onSubirExcel: () => void;
  tituloRef: RefObject<HTMLHeadingElement | null>;
}) {
  const idTitulo = useId();
  const pg = usePaginacion("ot.tarifario.filas");
  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-3">
      <div>
        <h2
          id={idTitulo}
          ref={tituloRef}
          tabIndex={-1}
          className="text-lg font-semibold text-[color:var(--di-heading)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
        >
          Filas del tarifario
        </h2>
        <p className={HINT_CLS}>
          {`Tarifario vigente de ${anio}. Se cotiza con el TOTAL de la fila base. Desplaza la tabla en horizontal para ver todas las columnas.`}
        </p>
      </div>
      <UiStateBoundary
        status={status === "ready" && filas.length === 0 ? "empty" : status}
        emptyMessage="Este año aún no tiene tarifario. Descarga la plantilla y sube el Excel para ver las filas."
        emptyCta={
          <Button size="sm" onClick={onSubirExcel}>
            Subir Excel
          </Button>
        }
        errorMessage="No se pudieron cargar las filas del tarifario."
        onRetry={onReintentar}
      >
        <p className="text-sm font-medium text-[color:var(--di-text-primary)]">{recuentoFilas(filas)}</p>
        <DataTable
          columns={COLUMNAS}
          rows={pg.paginar(filas)}
          getRowKey={(f) => f.id}
          minWidth={3000}
          ariaLabel={`Filas del tarifario ${anio}`}
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: filas.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      </UiStateBoundary>
    </section>
  );
}
