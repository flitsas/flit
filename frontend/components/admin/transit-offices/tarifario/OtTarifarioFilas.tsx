"use client";

import { useCallback, useId, useMemo, useState, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { iconoComo } from "@flit/ui/iconoComo";
import { useToast } from "@/components/admin/Toast";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { RowActions } from "@/components/atom/RowActions";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import type { OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { filtrarFilas, type AccesoresFiltro, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { cantidad, COLUMNAS_TARIFARIO, esCotizable, nombreFila, recuentoFilas } from "./columnas-tarifario";
import { FilaTarifarioFormModal } from "./FilaTarifarioFormModal";

const ACCESORES: AccesoresFiltro<OtTariffRow> = {
  columnas: Object.fromEntries(COLUMNAS_TARIFARIO.map((c) => [c.id, c.texto])),
};

/** Filtros de las 21 columnas; las opciones de selección son los valores que hay en el año. */
const filtrosDe = (filas: OtTariffRow[]): ColumnaFiltro[] =>
  COLUMNAS_TARIFARIO.map(({ id, encabezado, filtro, texto }) => ({
    id,
    label: encabezado,
    tipo: filtro,
    opciones:
      filtro === "seleccion"
        ? [...new Set(filas.map(texto))].sort((a, b) => a.localeCompare(b, "es")).map((v) => ({ value: v, label: v }))
        : undefined,
  }));

/**
 * Tarifario vigente del año: las 21 columnas de la plantilla, en el orden del servidor, con filtro por columna y la
 * corrección del TOTAL (HU #15295 §7, HU #15296 §4 y §6).
 */
export function OtTarifarioFilas({
  transitOfficeId,
  anio,
  status,
  filas,
  ocupado,
  onReintentar,
  onSubirExcel,
  onFilaGuardada,
  onRecargar,
  onEnfocarTitulo,
  tituloRef,
}: {
  transitOfficeId: string;
  anio: number;
  status: Exclude<UiStatus, "empty">;
  filas: OtTariffRow[];
  /** Hay una lectura o un guardado en curso: no se puede abrir la edición. */
  ocupado: boolean;
  onReintentar: () => void;
  onSubirExcel: () => void;
  onFilaGuardada: (guardada: OtTariffRow) => void;
  /** Vuelve a leer las filas porque la que se editaba cambió en el servidor. */
  onRecargar: () => void;
  /** Lleva el foco al título cuando desaparece el control que lo tenía. */
  onEnfocarTitulo: () => void;
  tituloRef: RefObject<HTMLHeadingElement | null>;
}) {
  const idTitulo = useId();
  const { show } = useToast();
  const [editando, setEditando] = useState<OtTariffRow | null>(null);
  const pg = usePaginacion("ot.tarifario.filas");
  const { setPage } = pg;
  const filtros = useTablaFiltros({
    columnas: useMemo(() => filtrosDe(filas), [filas]),
    onCambio: useCallback(() => setPage(1), [setPage]),
  });
  const { condiciones } = filtros;
  const visibles = useMemo(() => filtrarFilas(filas, condiciones, "", ACCESORES), [filas, condiciones]);

  function limpiarFiltros() {
    filtros.limpiar();
    onEnfocarTitulo();
  }

  function alGuardar(anterior: OtTariffRow, guardada: OtTariffRow) {
    setEditando(null);
    onFilaGuardada(guardada);
    show(
      !esCotizable(anterior) && esCotizable(guardada)
        ? "TOTAL actualizado. La fila ya se puede usar al cotizar."
        : "TOTAL actualizado.",
    );
    // Con un filtro aplicado la fila puede salir de la tabla, y con ella el lápiz que tenía el foco.
    if (filtrarFilas([guardada], condiciones, "", ACCESORES).length === 0) onEnfocarTitulo();
  }

  const columnas: DataTableColumn<OtTariffRow>[] = [
    ...COLUMNAS_TARIFARIO.map((c) => ({
      key: c.id,
      header: (
        // La tarjeta oculta la cabecera a la vista: sin esto quedarían 21 paradas de Tab invisibles.
        <EncabezadoFiltrable className="max-lg:hidden" filtros={filtros} columnaId={c.id}>
          {c.encabezado}
        </EncabezadoFiltrable>
      ),
      render: c.celda,
      align: c.alineacion,
      // En la tarjeta el rótulo ya va dentro de la celda: sin esto quedaría además el del kit, vacío.
      cellClassName: "max-lg:before:hidden",
    })),
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (f) => (
        <RowActions
          actions={[
            {
              icon: iconoComo("lapiz"),
              label: `Editar ${nombreFila(f)}`,
              tone: "primary",
              onClick: () => setEditando(f),
              disabled: ocupado,
            },
          ]}
        />
      ),
    },
  ];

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
        <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm font-medium text-[color:var(--di-text-primary)]">
          <p>{recuentoFilas(filas)}</p>
          <p aria-live="polite" aria-atomic="true">
            {filtros.hayFiltros && `Se muestran ${cantidad(visibles.length)} de ${cantidad(filas.length)}.`}
          </p>
          {filtros.hayFiltros && (
            <Button size="sm" variant="secondary" onClick={limpiarFiltros}>
              Limpiar filtros
            </Button>
          )}
        </div>
        <DataTable
          columns={columnas}
          rows={pg.paginar(visibles)}
          getRowKey={(f) => f.id}
          minWidth={3100}
          ariaLabel={`Filas del tarifario ${anio}`}
          emptyContent={
            // La celda mide lo que la tabla: el aviso se queda en la parte visible al desplazarla.
            <div className="lg:sticky lg:left-0 lg:w-fit">
              <TablaFiltrosVacio onLimpiar={limpiarFiltros} />
            </div>
          }
          pagination={{
            page: pg.page,
            pageSize: pg.pageSize,
            totalCount: visibles.length,
            onPageChange: pg.setPage,
            onPageSizeChange: pg.setPageSize,
          }}
        />
      </UiStateBoundary>
      {editando && (
        <FilaTarifarioFormModal
          modo="total"
          transitOfficeId={transitOfficeId}
          anio={anio}
          fila={editando}
          onClose={() => setEditando(null)}
          onGuardada={(guardada) => alGuardar(editando, guardada)}
          onRecargar={() => {
            setEditando(null);
            onRecargar();
          }}
        />
      )}
    </section>
  );
}
