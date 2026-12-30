"use client";

import { useCallback, useEffect, useId, useMemo, useRef, useState } from "react";
import { Button } from "@flit/ui/Button";
import { iconoComo } from "@flit/ui/iconoComo";
import { FOCO_VISIBLE_CLS } from "@/components/admin/montos-anuales/foco";
import { TituloPanel } from "@/components/admin/montos-anuales/TituloPanel";
import { useLectura } from "@/components/admin/montos-anuales/useLectura";
import { HINT_CLS } from "@/components/admin/plataforma/clases-tarifario/clases-tarifario-ui";
import { useToast } from "@/components/admin/Toast";
import { RotuloMovil } from "@/components/admin/transit-offices/tarifario/columnas-tarifario";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { CreateButton } from "@/components/atom/CreateButton";
import { DataTable, type DataTableColumn } from "@/components/atom/DataTable";
import { InlineAlert } from "@/components/atom/InlineAlert";
import { RowActions } from "@/components/atom/RowActions";
import { StatusBadge } from "@/components/atom/StatusBadge";
import { EncabezadoFiltrable, TablaFiltrosVacio } from "@/components/atom/TablaFiltrosBar";
import { usePaginacion } from "@/components/atom/usePaginacion";
import { listarTramosSoat, type SoatBand } from "@/lib/api/admin-plataforma-tarifas-soat";
import { filtrarFilas, type AccesoresFiltro, type ColumnaFiltro } from "@/lib/tablas/filtrar-filas";
import { useTablaFiltros } from "@/lib/tablas/useTablaFiltros";
import { EstadoTramoModal } from "./EstadoTramoModal";
import { TramoFormModal } from "./TramoFormModal";
import { describirRango } from "./tramos-ui";

const MOTIVO_BLOQUEO = "Espera a que terminen de guardarse las tarifas.";
const FALLO_LECTURA = "No se pudieron cargar los tramos de cilindraje.";

const estadoDe = (t: SoatBand) => (t.isActive ? "Activo" : "Inactivo");
const tarifasDe = (t: SoatBand) => (t.hasTariffs ? "Con tarifas" : "Sin tarifas");

const seleccion = (id: string, label: string, valores: string[]): ColumnaFiltro => ({
  id,
  label,
  tipo: "seleccion",
  opciones: valores.map((v) => ({ value: v, label: v })),
});
const COLUMNAS: ColumnaFiltro[] = [
  { id: "codigo", label: "Código", tipo: "texto" },
  { id: "nombre", label: "Nombre", tipo: "texto" },
  { id: "rango", label: "Rango", tipo: "texto" },
  seleccion("tarifas", "Tarifas", ["Con tarifas", "Sin tarifas"]),
  seleccion("estado", "Estado", ["Activo", "Inactivo"]),
];
const TEXTO = new Map<string, (t: SoatBand) => string>([
  ["codigo", (t) => t.code],
  ["nombre", (t) => t.name],
  ["rango", describirRango],
  ["tarifas", tarifasDe],
  ["estado", estadoDe],
]);
const ACCESORES: AccesoresFiltro<SoatBand> = { columnas: Object.fromEntries(TEXTO) };

const etiquetaEditar = (t: SoatBand) => `Editar tramo ${t.name}`;
const etiquetaEstado = (t: SoatBand) => `${t.isActive ? "Inactivar" : "Reactivar"} tramo ${t.name}`;

type Abierto = { modal: "crear" } | { modal: "editar"; tramo: SoatBand } | { modal: "estado"; tramo: SoatBand };

/** Tramos de cilindraje, comunes a todas las clases y años (HU #15300 §5). */
export function TramosTab({
  version,
  bloqueado,
  sinGuardarDe,
  pideNuevo,
  onCambio,
}: {
  /** Al cambiar, relee los tramos porque se guardaron tarifas. */
  version: number;
  /** Se están guardando tarifas: los tramos no se pueden cambiar. */
  bloqueado: boolean;
  /** Valores sin guardar de un tramo en Tarifas. */
  sinGuardarDe: (tramoId: string) => number;
  /** Aumenta cada vez que hay que llevar el foco a `Nuevo tramo`. */
  pideNuevo: number;
  /** Se creó o cambió un tramo. */
  onCambio: () => void;
}) {
  const idTitulo = useId();
  const { show } = useToast();
  const raizRef = useRef<HTMLElement>(null);
  const tituloRef = useRef<HTMLHeadingElement>(null);
  const nuevoRef = useRef<HTMLDivElement>(null);
  const [tramos, setTramos] = useState<SoatBand[]>([]);
  const lectura = useLectura(listarTramosSoat, setTramos, version);
  const [abierto, setAbierto] = useState<Abierto | null>(null);
  /** Acción de fila que recibe el foco; sin etiqueta, o si ya no está, lo recibe el título. */
  const [foco, setFoco] = useState<{ etiqueta?: string } | null>(null);

  const pg = usePaginacion("plataforma.tarifas-soat.tramos");
  const { setPage } = pg;
  const filtros = useTablaFiltros({ columnas: COLUMNAS, onCambio: useCallback(() => setPage(1), [setPage]) });
  const { condiciones } = filtros;
  const visibles = useMemo(() => filtrarFilas(tramos, condiciones, "", ACCESORES), [tramos, condiciones]);

  useEffect(() => {
    if (pideNuevo > 0) nuevoRef.current?.querySelector("button")?.focus();
  }, [pideNuevo]);

  useEffect(() => {
    if (!foco) return;
    const accion = [...(raizRef.current?.querySelectorAll<HTMLElement>("button[aria-label]") ?? [])].find(
      (b) => b.getAttribute("aria-label") === foco.etiqueta,
    );
    (accion ?? tituloRef.current)?.focus();
  }, [foco]);

  const enfocarTitulo = () => setFoco({});

  function limpiarFiltros() {
    filtros.limpiar();
    enfocarTitulo();
  }

  function reintentar() {
    lectura.recargar();
    enfocarTitulo();
  }

  /** Pone en la lista la respuesta del servidor; una lectura anterior en curso podría traerla sin este cambio. */
  function alGuardar(guardado: SoatBand, mensaje: string, etiqueta?: string) {
    const atrasados = lectura.interrumpir();
    setTramos((lista) => [...lista.filter((t) => t.id !== guardado.id), guardado].sort((a, b) => a.minCc - b.minCc));
    if (atrasados) lectura.recargar();
    setAbierto(null);
    const oculto = filtrarFilas([guardado], condiciones, "", ACCESORES).length === 0;
    show(oculto ? `${mensaje} Los filtros activos lo ocultan.` : mensaje);
    // Al crear, el foco vuelve solo al botón que abrió el modal.
    if (oculto) enfocarTitulo();
    else if (etiqueta) setFoco({ etiqueta });
    onCambio();
  }

  function cerrarYRecargar() {
    setAbierto(null);
    reintentar();
  }

  const columnas: DataTableColumn<SoatBand>[] = [
    ...COLUMNAS.map(({ id, label }, i) => ({
      key: id,
      header: (
        <EncabezadoFiltrable className="max-lg:hidden" filtros={filtros} columnaId={id}>
          {label}
        </EncabezadoFiltrable>
      ),
      render: (t: SoatBand) => (
        <>
          {i > 0 && <RotuloMovil>{label}</RotuloMovil>}
          {id === "estado" ? (
            <StatusBadge label={estadoDe(t)} tone={t.isActive ? "success" : "neutral"} />
          ) : (
            <span className="min-w-0 max-lg:[overflow-wrap:anywhere] lg:[overflow-wrap:break-word]">{TEXTO.get(id)?.(t)}</span>
          )}
        </>
      ),
      cellClassName: "max-lg:before:hidden",
    })),
    {
      key: "acciones",
      header: "Acciones",
      align: "right",
      render: (t) => (
        <RowActions
          actions={[
            {
              icon: iconoComo("lapiz"),
              label: etiquetaEditar(t),
              tone: "primary",
              onClick: () => setAbierto({ modal: "editar", tramo: t }),
              disabled: bloqueado,
              disabledTitle: MOTIVO_BLOQUEO,
            },
            {
              icon: iconoComo(t.isActive ? "papelera" : "check"),
              label: etiquetaEstado(t),
              tone: t.isActive ? "danger" : "primary",
              onClick: () => setAbierto({ modal: "estado", tramo: t }),
              disabled: bloqueado,
              disabledTitle: MOTIVO_BLOQUEO,
            },
          ]}
        />
      ),
    },
  ];

  return (
    <section ref={raizRef} aria-labelledby={idTitulo} className="flex min-w-0 flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <TituloPanel
          id={idTitulo}
          tituloRef={tituloRef}
          ayuda="Son los mismos para todas las clases y años. Un cilindraje sin tramo activo deja la renovación como No disponible."
        >
          Tramos de cilindraje
        </TituloPanel>
        <div ref={nuevoRef} className="flex flex-col items-start gap-1">
          <CreateButton
            label="Nuevo tramo"
            className={FOCO_VISIBLE_CLS}
            onClick={() => setAbierto({ modal: "crear" })}
            disabled={bloqueado}
          />
          {bloqueado && <p className={HINT_CLS}>{MOTIVO_BLOQUEO}</p>}
        </div>
      </div>

      <UiStateBoundary
        status={lectura.status === "ready" && tramos.length === 0 ? "empty" : lectura.status}
        emptyMessage="Aún no hay tramos de cilindraje. Crea el primero con los cortes confirmados."
        errorMessage={FALLO_LECTURA}
        onRetry={reintentar}
      >
        {lectura.error !== null && (
          <InlineAlert
            tone="error"
            action={
              <Button variant="ghost" size="sm" onClick={reintentar}>
                Reintentar
              </Button>
            }
          >
            {FALLO_LECTURA}
          </InlineAlert>
        )}
        {filtros.hayFiltros && (
          <div className="flex flex-wrap items-center gap-x-3 gap-y-2 text-sm font-medium text-[color:var(--di-text-primary)]">
            <p aria-live="polite" aria-atomic="true">
              {`Se muestran ${visibles.length} de ${tramos.length}.`}
            </p>
            <Button size="sm" variant="secondary" onClick={limpiarFiltros}>
              Limpiar filtros
            </Button>
          </div>
        )}
        <DataTable
          columns={columnas}
          rows={pg.paginar(visibles)}
          getRowKey={(t) => t.id}
          minWidth={880}
          ariaLabel="Tramos de cilindraje"
          emptyContent={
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

      {(abierto?.modal === "crear" || abierto?.modal === "editar") && (
        <TramoFormModal
          tramo={abierto.modal === "editar" ? abierto.tramo : undefined}
          tramos={tramos}
          onClose={() => setAbierto(null)}
          onGuardado={(guardado) =>
            abierto.modal === "crear"
              ? alGuardar(guardado, "Tramo creado.")
              : alGuardar(guardado, "Tramo actualizado.", etiquetaEditar(guardado))
          }
          onRecargar={async () => {
            const lista = await listarTramosSoat();
            lectura.interrumpir();
            setTramos(lista);
            return lista;
          }}
          onCerrarYRecargar={cerrarYRecargar}
        />
      )}
      {abierto?.modal === "estado" && (
        <EstadoTramoModal
          tramo={abierto.tramo}
          tramos={tramos}
          sinGuardar={sinGuardarDe(abierto.tramo.id)}
          onClose={() => setAbierto(null)}
          onGuardado={(guardado) =>
            alGuardar(guardado, guardado.isActive ? "Tramo reactivado." : "Tramo inactivado.", etiquetaEstado(guardado))
          }
          onCerrarYRecargar={cerrarYRecargar}
        />
      )}
    </section>
  );
}
