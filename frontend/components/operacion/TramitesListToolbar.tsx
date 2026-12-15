'use client';

import type { ReactNode } from 'react';
import { Icono } from "@flit/ui/Icono";
import { Tooltip } from '@flit/ui/Tooltip';
import { ActionsMenu, type ActionsMenuItem } from '@/components/atom/ActionsMenu';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { FamiliaTabs, type TotalesFamilia } from './FamiliaTabs';
import { controlClaroCls } from './tramites-control-styles';

/**
 * Barra del listado de Trámites (`flit-tramites-chrome`), propuesta A del rediseño:
 *  - Fila 1: pestañas de familia (tipo oración, con total) sobre una línea continua.
 *  - Fila 2, a la izquierda: buscar y ver — el slot `actions` (búsqueda, Periodo, Filtros, Columnas) + «Prioritarios».
 *    A la derecha: datos y acciones — «Actualizar» (icono), «Exportar» y UN solo botón relleno «Acciones ▾».
 * Presentacional.
 */
interface Props {
  /** Familia seleccionada; cadena vacía = todas. */
  modalidad: '' | ProcedureFamily;
  /** HU #13665 — familias con permiso Ver; sin la prop, todas. */
  familias?: readonly ProcedureFamily[];
  onModalidadChange: (v: '' | ProcedureFamily) => void;
  /** Totales por pestaña; sin ellos (o ante un fallo del servicio) las pestañas van sin números. */
  totales?: TotalesFamilia | null;
  onRefresh: () => void;
  loading?: boolean;
  /** ¿Hay algún filtro activo (búsqueda/modalidad/estado/compañía)? Lo calcula el contenedor. */
  hasActiveFilters: boolean;
  /** HU #10536 — filtro "solo prioritarios". */
  soloPrioritarios: boolean;
  onPrioritariosChange: (v: boolean) => void;
  /** Búsqueda, Periodo, Filtros, Columnas — a la izquierda, antes de «Prioritarios». */
  actions?: ReactNode;
  /** «Exportar», ya montado por el contenedor (secundario, a la derecha). */
  exportAction?: ReactNode;
  /** Ítems de «Acciones ▾» (cambio masivo, carga masiva). Sin ítems el botón no existe. */
  accionesItems?: readonly ActionsMenuItem[];
}

export function TramitesListToolbar({
  modalidad,
  familias,
  onModalidadChange,
  totales,
  onRefresh,
  loading = false,
  hasActiveFilters,
  soloPrioritarios,
  onPrioritariosChange,
  actions,
  exportAction,
  accionesItems = [],
}: Props) {
  const estadoFiltrado = [
    hasActiveFilters ? 'filtros activos' : null,
    soloPrioritarios ? 'solo prioritarios' : null,
  ]
    .filter(Boolean)
    .join(' · ');

  return (
    <div className="flex min-w-0 flex-col gap-3">
      <FamiliaTabs
        value={modalidad}
        onChange={onModalidadChange}
        familias={familias}
        totales={totales}
        lineaContinua
      />

      <div
        className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2"
        data-testid="tramites-barra"
      >
        {/* Izquierda: buscar y ver. En celular ocupa todo el ancho y el buscador también. */}
        <div className="flex w-full min-w-0 flex-wrap items-center gap-2 lg:w-auto lg:flex-1">
          {actions}
          <button
            type="button"
            onClick={() => onPrioritariosChange(!soloPrioritarios)}
            aria-pressed={soloPrioritarios}
            aria-label="Mostrar solo trámites prioritarios"
            title={soloPrioritarios ? 'Mostrando solo prioritarios' : 'Mostrar solo prioritarios'}
            className={controlClaroCls(soloPrioritarios, 'ambar')}
            data-testid="tramites-prioritarios"
          >
            <Icono
              nombre="medalla"
              className="h-4 w-4"
              style={soloPrioritarios ? { fill: 'currentColor' } : { fill: 'transparent' }}
            />
            Prioritarios
          </button>
        </div>

        {/* Derecha: datos y acciones. */}
        <div className="flex flex-wrap items-center gap-2 max-lg:w-full">
          <Tooltip contenido="Actualizar">
            <button
              type="button"
              onClick={onRefresh}
              disabled={loading}
              aria-label="Actualizar listado de trámites"
              className={`${controlClaroCls(false)} w-9 px-0`}
              data-testid="tramites-actualizar"
            >
              <Icono nombre="reintento" className={`h-4 w-4 ${loading ? 'animate-spin' : ''}`} />
            </button>
          </Tooltip>
          {exportAction}
          {accionesItems.length > 0 ? (
            <ActionsMenu
              variante="relleno"
              items={[...accionesItems]}
              ariaLabel="Acciones masivas de trámites"
              triggerLabel="Acciones"
            />
          ) : null}
        </div>
      </div>

      <p className="sr-only" role="status" aria-live="polite">
        {estadoFiltrado}
      </p>
    </div>
  );
}
