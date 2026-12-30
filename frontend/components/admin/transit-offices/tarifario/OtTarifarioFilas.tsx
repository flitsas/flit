"use client";

import { useCallback, useId, useMemo, useState, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { iconoComo } from "@flit/ui/iconoComo";
import { useToast } from "@/components/admin/Toast";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { RowActions } from "@/components/atom/RowActions";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { esNoEncontrado, listarOpcionesTarifario, type OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { filtrarFilas, type AccesoresFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import {
  cantidad,
  COLUMNA_ORIGEN,
  COLUMNAS_TARIFARIO,
  esCotizable,
  filtrosDe,
  nombreFila,
  recuentoFilas,
} from "./columnas-tarifario";
import { CorregirTotalModal } from "./CorregirTotalModal";
import { FilaTarifarioFormModal } from "./FilaTarifarioFormModal";
import { RetirarFilaModal } from "./RetirarFilaModal";
import { useCarga } from "./useCarga";

const ACCESORES: AccesoresFiltro<OtTariffRow> = {
  columnas: Object.fromEntries([...COLUMNAS_TARIFARIO, COLUMNA_ORIGEN].map((c) => [c.id, c.texto])),
};

type Dialogo = { tipo: "crear" } | { tipo: "editar" | "retirar"; fila: OtTariffRow };

/**
 * Tarifario vigente del año: las 21 columnas de la plantilla, en el orden del servidor, con filtro por columna, y
 * crear, editar y retirar filas (HU #15295 §7, HU #15296 §4, HU #15319). Con un servidor que aún no publica las rutas de
 * filas, solo se corrige el TOTAL.
 */
export function OtTarifarioFilas({
  transitOfficeId,
  anio,
  status,
  filas,
  ocupado,
  onReintentar,
  onSubirExcel,
  onCambio,
  onRecargar,
  onSinAcceso,
  onEnfocarTitulo,
  tituloRef,
}: {
  transitOfficeId: string;
  anio: number;
  status: Exclude<UiStatus, "empty">;
  filas: OtTariffRow[];
  /** Hay una lectura o un guardado en curso: no se puede crear, editar ni retirar. */
  ocupado: boolean;
  onReintentar: () => void;
  onSubirExcel: () => void;
  /** Una fila se guardó o se retiró en el servidor. Recibe cómo cambia la lista vigente. */
  onCambio: (cambiar: (filas: OtTariffRow[]) => OtTariffRow[]) => void;
  /** Vuelve a leer las filas porque la que se usaba cambió en el servidor. */
  onRecargar: () => void;
  onSinAcceso: () => void;
  /** Lleva el foco al título cuando desaparece el control que lo tenía. */
  onEnfocarTitulo: () => void;
  tituloRef: RefObject<HTMLHeadingElement | null>;
}) {
  const idTitulo = useId();
  const { show } = useToast();
  const [dialogo, setDialogo] = useState<Dialogo | null>(null);
  const opciones = useCarga(listarOpcionesTarifario, onSinAcceso);
  const conOrigen = filas.some((f) => f.origin !== undefined);
  /** El servidor publica las rutas de filas; `null` mientras no se sabe. Un fallo distinto de 404 se reintenta en el modal. */
  const conRutasDeFilas = esNoEncontrado(opciones.error)
    ? false
    : opciones.datos !== null || opciones.error !== null || conOrigen || null;
  const definiciones = useMemo(() => (conOrigen ? [...COLUMNAS_TARIFARIO, COLUMNA_ORIGEN] : COLUMNAS_TARIFARIO), [conOrigen]);
  const pg = usePaginacion("ot.tarifario.filas");
  const { setPage } = pg;
  const filtros = useTablaFiltros({
    columnas: useMemo(() => filtrosDe(definiciones, filas), [definiciones, filas]),
    onCambio: useCallback(() => setPage(1), [setPage]),
  });
  const { condiciones } = filtros;
  const visibles = useMemo(() => filtrarFilas(filas, condiciones, "", ACCESORES), [filas, condiciones]);

  function limpiarFiltros() {
    filtros.limpiar();
    onEnfocarTitulo();
  }

  const cerrar = () => setDialogo(null);
  const recargar = () => {
    cerrar();
    onRecargar();
  };
  const pasaFiltros = (fila: OtTariffRow) => filtrarFilas([fila], condiciones, "", ACCESORES).length > 0;

  function alGuardar(anterior: OtTariffRow | null, guardada: OtTariffRow, aviso: string) {
    cerrar();
    onCambio((vigentes) =>
      anterior ? vigentes.map((f) => (f.id === anterior.id ? guardada : f)) : [...vigentes, guardada],
    );
    const visible = pasaFiltros(guardada);
    const yaCotiza = anterior !== null && !esCotizable(anterior) && esCotizable(guardada);
    show(
      [aviso, yaCotiza && "La fila ya se puede usar al cotizar.", !visible && "Los filtros activos la ocultan."]
        .filter(Boolean)
        .join(" "),
    );
    // La fila nueva queda al final: se muestra su página.
    if (!anterior && visible) setPage(Math.ceil((visibles.length + 1) / pg.pageSize));
    // El control que abrió el modal desaparece con el estado vacío, o si la fila sale del filtro.
    if (anterior ? !visible : filas.length === 0) onEnfocarTitulo();
  }

  function alRetirar(retirada: OtTariffRow) {
    cerrar();
    onCambio((vigentes) => vigentes.filter((f) => f.id !== retirada.id));
    show("Fila retirada.");
    onEnfocarTitulo();
  }

  const columnas: DataTableColumn<OtTariffRow>[] = [
    ...definiciones.map((c) => ({
      key: c.id,
      header: (
        // La tarjeta oculta la cabecera a la vista: sin esto quedarían más de 20 paradas de Tab invisibles.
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
              onClick: () => setDialogo({ tipo: "editar", fila: f }),
              disabled: ocupado || conRutasDeFilas === null,
            },
            ...(conRutasDeFilas
              ? [
                  {
                    icon: iconoComo("papelera"),
                    label: `Retirar ${nombreFila(f)}`,
                    tone: "danger" as const,
                    onClick: () => setDialogo({ tipo: "retirar", fila: f }),
                    disabled: ocupado,
                  },
                ]
              : []),
          ]}
        />
      ),
    },
  ];

  const comunes = { transitOfficeId, anio, onClose: cerrar, onRecargar: recargar, onSinAcceso };

  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2
          id={idTitulo}
          ref={tituloRef}
          tabIndex={-1}
          className="text-lg font-semibold text-[color:var(--di-heading)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
        >
          Filas del tarifario
        </h2>
        {conRutasDeFilas && status === "ready" && filas.length > 0 && (
          <CreateButton label="Nueva fila" onClick={() => setDialogo({ tipo: "crear" })} disabled={ocupado} />
        )}
        <p className={`${HINT_CLS} w-full`}>
          {`Tarifario vigente de ${anio}. Se cotiza con el TOTAL de la fila base. Desplaza la tabla en horizontal para ver todas las columnas.${conOrigen ? " Origen y Acciones no forman parte de la plantilla." : ""}`}
        </p>
      </div>
      <UiStateBoundary
        status={status === "ready" && filas.length === 0 ? "empty" : status}
        emptyMessage="Este año aún no tiene tarifario. Descarga la plantilla y sube el Excel para ver las filas."
        emptyCta={
          <span className="inline-flex flex-wrap justify-center gap-2">
            <Button size="sm" onClick={onSubirExcel}>
              Subir Excel
            </Button>
            {conRutasDeFilas && (
              <Button size="sm" variant="secondary" onClick={() => setDialogo({ tipo: "crear" })} disabled={ocupado}>
                Nueva fila
              </Button>
            )}
          </span>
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
          minWidth={conOrigen ? 3300 : 3100}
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
      {dialogo?.tipo === "editar" && !conRutasDeFilas && (
        <CorregirTotalModal
          {...comunes}
          fila={dialogo.fila}
          onGuardada={(guardada) => alGuardar(dialogo.fila, guardada, "TOTAL actualizado.")}
        />
      )}
      {conRutasDeFilas && dialogo && dialogo.tipo !== "retirar" && (
        <FilaTarifarioFormModal
          {...comunes}
          fila={dialogo.tipo === "editar" ? dialogo.fila : null}
          opciones={opciones}
          onGuardada={(guardada) =>
            dialogo.tipo === "editar"
              ? alGuardar(dialogo.fila, guardada, "Fila actualizada.")
              : alGuardar(null, guardada, "Fila creada.")
          }
        />
      )}
      {conRutasDeFilas && dialogo?.tipo === "retirar" && (
        <RetirarFilaModal {...comunes} fila={dialogo.fila} onRetirada={() => alRetirar(dialogo.fila)} />
      )}
    </section>
  );
}
