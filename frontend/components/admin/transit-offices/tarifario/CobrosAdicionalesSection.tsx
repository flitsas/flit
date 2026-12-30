"use client";

import { useCallback, useId, useMemo, useState, type RefObject } from "react";
import { Button } from "@flit/ui/Button";
import { iconoComo } from "@flit/ui/iconoComo";
import { useToast } from "@/components/admin/Toast";
import { UiStateBoundary, type UiStatus } from "@/components/admin/UiStateBoundary";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { RowActions } from "@/components/atom/RowActions";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import type { OtAdditionalCharge } from "@/lib/api/admin-ot-tarifario";
import { filtrarFilas, type AccesoresFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { CobroAdicionalFormModal } from "./CobroAdicionalFormModal";
import { COLUMNAS_COBRO_VIGENTE, nombreCobro } from "./columnas-cobros";
import { cantidad, filtrosDe, RotuloMovil } from "./columnas-tarifario";
import { RetirarCobroModal } from "./RetirarCobroModal";
import { useDesfase } from "./useDesfase";

const ACCESORES: AccesoresFiltro<OtAdditionalCharge> = {
  columnas: Object.fromEntries(COLUMNAS_COBRO_VIGENTE.map((c) => [c.id, c.texto])),
};

/** Los que cumplen el filtro: primero los que son aviso; dentro de cada grupo se respeta el orden del servidor. */
function ordenar(cobros: OtAdditionalCharge[], condiciones: Parameters<typeof filtrarFilas>[1]): OtAdditionalCharge[] {
  const cumplen = filtrarFilas(cobros, condiciones, "", ACCESORES);
  return [...cumplen.filter((c) => c.isNotice), ...cumplen.filter((c) => !c.isNotice)];
}

type Dialogo = { tipo: "crear" } | { tipo: "editar" | "retirar"; cobro: OtAdditionalCharge };

/**
 * Cobros que el organismo publica aparte del tarifario (HU #15318). Son avisos: no entran en ningún TOTAL y por eso aquí
 * no hay sumas ni recuentos de dinero.
 */
export function CobrosAdicionalesSection({
  transitOfficeId,
  anio,
  status,
  cobros,
  ocupado,
  onReintentar,
  onCambio,
  onRecargar,
  onSinAcceso,
  onEnfocarTitulo,
  tituloRef,
}: {
  transitOfficeId: string;
  anio: number;
  status: Exclude<UiStatus, "empty">;
  cobros: OtAdditionalCharge[];
  /** Hay una lectura o un guardado en curso: no se puede crear, editar ni retirar. */
  ocupado: boolean;
  onReintentar: () => void;
  /** Un cobro se guardó o se retiró en el servidor. */
  onCambio: (cobros: OtAdditionalCharge[]) => void;
  /** Vuelve a leer los cobros porque cambiaron en el servidor. */
  onRecargar: (cambioElTarifario: boolean) => void;
  onSinAcceso: () => void;
  /** Lleva el foco al título cuando desaparece el control que lo tenía. */
  onEnfocarTitulo: () => void;
  tituloRef: RefObject<HTMLHeadingElement | null>;
}) {
  const idTitulo = useId();
  const { show } = useToast();
  const [dialogo, setDialogo] = useState<Dialogo | null>(null);
  const pg = usePaginacion("ot.tarifario.cobros");
  const { setPage } = pg;
  const filtros = useTablaFiltros({
    columnas: useMemo(() => filtrosDe(COLUMNAS_COBRO_VIGENTE, cobros), [cobros]),
    onCambio: useCallback(() => setPage(1), [setPage]),
  });
  const { condiciones } = filtros;
  const visibles = useMemo(() => ordenar(cobros, condiciones), [cobros, condiciones]);

  const desfase = useDesfase(onRecargar);

  const cerrar = () => {
    setDialogo(null);
    desfase.ponerAlDia();
  };

  function limpiarFiltros() {
    filtros.limpiar();
    onEnfocarTitulo();
  }

  function alGuardar(anterior: OtAdditionalCharge | null, guardado: OtAdditionalCharge) {
    setDialogo(null);
    const vigentes = anterior ? cobros.map((c) => (c.id === anterior.id ? guardado : c)) : [...cobros, guardado];
    onCambio(vigentes);
    show(anterior ? "Cobro adicional actualizado." : "Cobro adicional creado.");
    // El control que abrió el modal desaparece con el estado vacío o si el cobro sale del filtro o de la página. Si cambia el
    // nombre del cobro, que es su etiqueta, se vuelve a montar.
    const sinDisparador = anterior
      ? nombreCobro(anterior) !== nombreCobro(guardado) || !pg.paginar(ordenar(vigentes, condiciones)).includes(guardado)
      : cobros.length === 0;
    if (sinDisparador) onEnfocarTitulo();
    desfase.ponerAlDia();
  }

  function alRetirar(retirado: OtAdditionalCharge) {
    setDialogo(null);
    onCambio(cobros.filter((c) => c.id !== retirado.id));
    show("Cobro adicional retirado.");
    onEnfocarTitulo();
    desfase.ponerAlDia();
  }

  const columnas: DataTableColumn<OtAdditionalCharge>[] = [
    ...COLUMNAS_COBRO_VIGENTE.map((c, i) => ({
      key: c.id,
      header: (
        // La tarjeta oculta la cabecera a la vista: sin esto quedarían paradas de Tab invisibles.
        <EncabezadoFiltrable className="max-lg:hidden" filtros={filtros} columnaId={c.id}>
          {c.encabezado}
        </EncabezadoFiltrable>
      ),
      render: (cobro: OtAdditionalCharge) => {
        const contenido = c.celda?.(cobro) ?? c.texto(cobro);
        // La primera celda es el título de la tarjeta.
        return i === 0 ? (
          contenido
        ) : (
          <>
            <RotuloMovil>{c.encabezado}</RotuloMovil>
            {contenido}
          </>
        );
      },
      align: c.alineacion,
      // El rótulo ya va dentro de la celda: sin esto quedaría además el del kit, vacío.
      cellClassName: "max-lg:before:hidden max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]",
    })),
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (cobro) => (
        <RowActions
          actions={[
            {
              icon: iconoComo("lapiz"),
              label: `Editar cobro ${nombreCobro(cobro)}`,
              tone: "primary",
              onClick: () => setDialogo({ tipo: "editar", cobro }),
              disabled: ocupado,
            },
            {
              icon: iconoComo("papelera"),
              label: `Retirar cobro ${nombreCobro(cobro)}`,
              tone: "danger",
              onClick: () => setDialogo({ tipo: "retirar", cobro }),
              disabled: ocupado,
            },
          ]}
        />
      ),
    },
  ];

  const nuevo = <CreateButton label="Nuevo cobro" onClick={() => setDialogo({ tipo: "crear" })} disabled={ocupado} />;

  return (
    <section aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2
          id={idTitulo}
          ref={tituloRef}
          tabIndex={-1}
          className="text-lg font-semibold text-[color:var(--di-heading)] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
        >
          Cobros adicionales
        </h2>
        {status === "ready" && cobros.length > 0 && nuevo}
      </div>
      <UiStateBoundary
        status={status === "ready" && cobros.length === 0 ? "empty" : status}
        emptyMessage={`Este organismo no tiene cobros adicionales registrados para ${anio}.`}
        emptyCta={nuevo}
        errorMessage="No se pudieron cargar los cobros adicionales."
        onRetry={onReintentar}
      >
        {cobros.some((c) => c.isNotice) && (
          <InlineAlert tone="info" vivo={false}>
            Estos cobros no están incluidos en el TOTAL. Se muestran como aviso y no se suman a la cotización.
          </InlineAlert>
        )}
        <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm font-medium text-[color:var(--di-text-primary)]">
          <p aria-live="polite" aria-atomic="true">
            {filtros.hayFiltros && `Se muestran ${cantidad(visibles.length)} de ${cantidad(cobros.length)}.`}
          </p>
          {filtros.hayFiltros && visibles.length > 0 && (
            <Button size="sm" variant="secondary" onClick={limpiarFiltros}>
              Limpiar filtros
            </Button>
          )}
        </div>
        <DataTable
          columns={columnas}
          rows={pg.paginar(visibles)}
          getRowKey={(c) => c.id}
          minWidth={1200}
          ariaLabel={`Cobros adicionales ${anio}`}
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
      {dialogo && dialogo.tipo !== "retirar" && (
        <CobroAdicionalFormModal
          transitOfficeId={transitOfficeId}
          anio={anio}
          cobro={dialogo.tipo === "editar" ? dialogo.cobro : null}
          onClose={cerrar}
          onGuardado={(guardado) => alGuardar(dialogo.tipo === "editar" ? dialogo.cobro : null, guardado)}
          onError={desfase.anotar}
          onSinAcceso={onSinAcceso}
        />
      )}
      {dialogo?.tipo === "retirar" && (
        <RetirarCobroModal
          transitOfficeId={transitOfficeId}
          anio={anio}
          cobro={dialogo.cobro}
          onClose={cerrar}
          onRetirado={() => alRetirar(dialogo.cobro)}
          onError={desfase.anotar}
          onSinAcceso={onSinAcceso}
        />
      )}
    </section>
  );
}
