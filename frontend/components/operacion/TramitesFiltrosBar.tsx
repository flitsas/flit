'use client';

import { useEffect, useId, useRef, useState, type ReactNode, type RefObject } from 'react';
import { Icono } from "@flit/ui/Icono";
import { buttonClass } from '@flit/ui/Button';
import { TRAMITES_INPUT_CLS, controlCls, controlClaroCls } from './tramites-control-styles';
import {
  ConditionEditor,
  QueryFieldPicker,
  describeCondition,
} from '@/components/consultas/QueryFilterBar';
import type { QueryCondition, QueryField } from '@/lib/api/queries';
import { COPY } from '@/lib/copy/copy-catalog';

/** Ayuda de la búsqueda múltiple: tooltip (pantallas angostas) y descripción para lector de pantalla. */
const BUSQUEDA_AYUDA =
  'Puedes buscar varios radicados, placas o VIN a la vez separándolos con coma. Ejemplo: AAA111, BBB222';

/**
 * Fila de acciones compactas del listado de trámites (Track A). Reemplaza a la tarjeta blanca de
 * filtros SIEMPRE visible (~185px de alto, casi muda en reposo): ahora vive DENTRO de la fila de
 * tabs de `TramitesListToolbar` (prop `actions`), como búsqueda + dos popovers (Periodo, + Filtro)
 * + el `ColumnSelector`. La tabla queda como foco de la pantalla.
 *
 * Puramente presentacional: todo el estado (draft/aplicado) vive en `TramitesTable`, que decide
 * cuándo convertir "Periodo" en `createdFrom/createdTo` o `updatedFrom/updatedTo` (ver
 * `rangoDePeriodo` más abajo) y qué filtros específicos router a las llamadas del API.
 */

export type RangoSobre = 'created' | 'updated';

/** Opción inicial "Sin periodo" primero: no se impone un filtro de fechas que hoy no existe. */
export const PERIODOS = [
  'Sin periodo',
  'Hoy',
  'Últimos 7 días',
  'Últimos 30 días',
  'Últimos 90 días',
  'Mes actual',
  'Mes anterior',
  'Rango propio',
] as const;
export type Periodo = (typeof PERIODOS)[number];

// HU #14476 — `.control` del prototipo, compartido con Validaciones (ver tramites-control-styles).
export const INPUT_CLS = TRAMITES_INPUT_CLS;
export const POPOVER_SURFACE_CLS =
  'rounded-[9px] border border-[color:var(--di-border)] bg-[var(--di-surface-elevated)] shadow-[var(--kit-sombra)]';


/**
 * Calcula el rango de fechas (local, `yyyy-mm-dd`) que corresponde a un periodo predefinido.
 * Aritmética de fecha LOCAL (no `toISOString()`, que desplaza por zona horaria). `Rango propio` y
 * `Sin periodo` devuelven `null`: el primero lo llena el usuario a mano, el segundo no filtra.
 */
export function rangoDePeriodo(periodo: string, hoy: Date): { desde: string; hasta: string } | null {
  const fmt = (d: Date) => {
    const y = d.getFullYear();
    const m = String(d.getMonth() + 1).padStart(2, '0');
    const day = String(d.getDate()).padStart(2, '0');
    return `${y}-${m}-${day}`;
  };
  const hoyLocal = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate());
  const restarDias = (dias: number) => {
    const copia = new Date(hoyLocal);
    copia.setDate(copia.getDate() - dias);
    return copia;
  };

  switch (periodo) {
    case 'Hoy':
      return { desde: fmt(hoyLocal), hasta: fmt(hoyLocal) };
    case 'Últimos 7 días':
      return { desde: fmt(restarDias(6)), hasta: fmt(hoyLocal) };
    case 'Últimos 30 días':
      return { desde: fmt(restarDias(29)), hasta: fmt(hoyLocal) };
    case 'Últimos 90 días':
      return { desde: fmt(restarDias(89)), hasta: fmt(hoyLocal) };
    case 'Mes actual': {
      const primero = new Date(hoyLocal.getFullYear(), hoyLocal.getMonth(), 1);
      return { desde: fmt(primero), hasta: fmt(hoyLocal) };
    }
    case 'Mes anterior': {
      const primero = new Date(hoyLocal.getFullYear(), hoyLocal.getMonth() - 1, 1);
      const ultimo = new Date(hoyLocal.getFullYear(), hoyLocal.getMonth(), 0);
      return { desde: fmt(primero), hasta: fmt(ultimo) };
    }
    default:
      // 'Rango propio' y 'Sin periodo'.
      return null;
  }
}

/** Rótulo + control apilados, mismo patrón `Field` de la propuesta (label real, no placeholder). */
export function Field({
  label,
  children,
  className = '',
}: {
  label: string;
  children: ReactNode;
  className?: string;
}) {
  return (
    <label className={`flex flex-col gap-1 ${className}`}>
      <span className="text-xs font-semibold uppercase tracking-wide text-muted-foreground">{label}</span>
      {children}
    </label>
  );
}

/** Cierre por clic fuera Y por Escape, con el foco devuelto al disparador. */
export function usePopoverDismiss(
  open: boolean,
  onClose: () => void,
  triggerRef: RefObject<HTMLElement | null>,
) {
  const panelRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        onClose();
        triggerRef.current?.focus();
      }
    };
    const onPointerDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (panelRef.current?.contains(target) || triggerRef.current?.contains(target)) return;
      onClose();
    };
    document.addEventListener('keydown', onKeyDown);
    document.addEventListener('mousedown', onPointerDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      document.removeEventListener('mousedown', onPointerDown);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, onClose]);
  return panelRef;
}

const RANGO_SOBRE_OPTIONS: { value: RangoSobre; label: string }[] = [
  { value: 'created', label: COPY.A04 },
  { value: 'updated', label: 'Última actualización' },
];

export interface PeriodoPopoverProps {
  /**
   * Sobre qué fecha se aplica el periodo. Opcional: una pantalla con una sola fecha filtrable
   * (Validación de Identidad, HU #12707) no lo pasa y el selector «Rango sobre» no se pinta.
   */
  rangoSobre?: RangoSobre;
  onRangoSobreChange?: (v: RangoSobre) => void;
  periodo: string;
  onPeriodoChange: (v: string) => void;
  rangoPropioDesde: string;
  rangoPropioHasta: string;
  onRangoPropioDesdeChange: (v: string) => void;
  onRangoPropioHastaChange: (v: string) => void;
  onAplicar: () => void;
  /** Botón claro con borde (barra rediseñada de /tramites); sin la prop, el estilo de siempre. */
  claro?: boolean;
}

export function PeriodoPopover({
  rangoSobre,
  onRangoSobreChange,
  periodo,
  onPeriodoChange,
  rangoPropioDesde,
  rangoPropioHasta,
  onRangoPropioDesdeChange,
  onRangoPropioHastaChange,
  onAplicar,
  claro = false,
}: PeriodoPopoverProps) {
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const close = () => setOpen(false);
  const panelRef = usePopoverDismiss(open, close, triggerRef);
  const panelId = useId();
  const activo = periodo !== 'Sin periodo';

  const handleLimpiar = () => {
    onPeriodoChange('Sin periodo');
    onRangoPropioDesdeChange('');
    onRangoPropioHastaChange('');
    close();
  };
  const handleAplicar = () => {
    onAplicar();
    close();
  };

  return (
    <div className="relative">
      <button
        ref={triggerRef}
        type="button"
        onClick={() => setOpen((v) => !v)}
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        className={claro ? controlClaroCls(activo) : controlCls(activo)}
      >
        {claro ? <Icono nombre="calendario" className="h-3.5 w-3.5" /> : null}
        {activo ? periodo : 'Periodo'}
        <Icono nombre="abajo" className="h-3.5 w-3.5" />
      </button>
      {open ? (
        <div
          ref={panelRef}
          id={panelId}
          role="dialog"
          aria-label="Elegir periodo"
          className={`absolute right-0 top-full z-30 mt-2 w-64 p-3 ${POPOVER_SURFACE_CLS}`}
        >
          {rangoSobre && onRangoSobreChange ? (
            <>
              <Field label="Rango sobre">
                <select
                  value={rangoSobre}
                  onChange={(e) => onRangoSobreChange(e.target.value as RangoSobre)}
                  className={INPUT_CLS}
                >
                  {RANGO_SOBRE_OPTIONS.map((o) => (
                    <option key={o.value} value={o.value}>
                      {o.label}
                    </option>
                  ))}
                </select>
              </Field>

              <div className="h-2" aria-hidden="true" />
            </>
          ) : null}

          <Field label="Periodo">
            <select
              value={periodo}
              onChange={(e) => onPeriodoChange(e.target.value)}
              className={INPUT_CLS}
            >
              {PERIODOS.map((p) => (
                <option key={p} value={p}>
                  {p}
                </option>
              ))}
            </select>
          </Field>

          {periodo === 'Rango propio' ? (
            <>
              <div className="h-2" aria-hidden="true" />
              <Field label="Fecha inicial">
                <input
                  type="date"
                  value={rangoPropioDesde}
                  onChange={(e) => onRangoPropioDesdeChange(e.target.value)}
                  aria-label="Fecha inicial del rango propio"
                  className={INPUT_CLS}
                />
              </Field>
              <div className="h-2" aria-hidden="true" />
              <Field label="Fecha final">
                <input
                  type="date"
                  value={rangoPropioHasta}
                  onChange={(e) => onRangoPropioHastaChange(e.target.value)}
                  aria-label="Fecha final del rango propio"
                  className={INPUT_CLS}
                />
              </Field>
            </>
          ) : null}

          <div className="mt-3 flex items-center justify-end gap-2 border-t border-[color:var(--di-divider)] pt-3">
            <button
              type="button"
              onClick={handleLimpiar}
              className={buttonClass({ variant: 'secondary', size: 'sm' })}
            >
              Limpiar
            </button>
            <button
              type="button"
              onClick={handleAplicar}
              className={buttonClass({ variant: 'primary', size: 'sm' })}
            >
              Aplicar
            </button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

interface FiltroEspecificoPopoverProps {
  /** El catálogo del servidor: qué se puede filtrar y con qué operadores. */
  fields: QueryField[];
  /** Las condiciones EN BORRADOR — se aplican al listado al pulsar "Aplicar". */
  condiciones: QueryCondition[];
  onCondicionesChange: (condiciones: QueryCondition[]) => void;
  condicionesCount: number;
  onAplicar: () => void;
  onEmpezarDeCero: () => void;
  empezarDeCeroDisabled: boolean;
  testIdPrefix: string;
  /** Qué pintar en lugar de la lista cuando el catálogo no cargó. */
  fieldsError?: ReactNode;
  claro?: boolean;
}

/**
 * El panel de filtros del listado (HU #12107, rehecho tras la validación).
 *
 * <p>Es de UN nivel: al abrirlo se ve directamente QUÉ se puede filtrar, y elegir un campo cambia
 * el contenido del mismo panel por su editor, con un «Volver». Antes se montaba aquí dentro la
 * barra entera de Consultas, con su propio botón «+ Filtro» que abría un panel flotante ENCIMA de
 * este: dos superficies apiladas y dos clics para llegar a la primera pregunta.</p>
 *
 * <p>Tampoco lleva ya un selector de compañía propio. La compañía es un filtro más y viaja en el
 * catálogo del servidor, dentro del grupo «Alcance» — igual que en Consultas. El selector local
 * además solo sabía de las compañías presentes en la página cargada y filtraba sobre ella, así que
 * escondía filas en vez de acotar la consulta.</p>
 */
function FiltroEspecificoPopover({
  fields,
  condiciones,
  onCondicionesChange,
  condicionesCount,
  onAplicar,
  onEmpezarDeCero,
  empezarDeCeroDisabled,
  testIdPrefix,
  fieldsError,
  claro = false,
}: FiltroEspecificoPopoverProps) {
  const [open, setOpen] = useState(false);
  // `null` = viendo la lista de campos; una cadena = editando ese campo dentro del mismo panel.
  const [editando, setEditando] = useState<string | null>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const close = () => {
    setOpen(false);
    setEditando(null);
  };
  const panelRef = usePopoverDismiss(open, close, triggerRef);
  const panelId = useId();
  const count = condicionesCount;

  const campoEditado = editando ? fields.find((f) => f.id === editando) : undefined;

  const handleAplicar = () => {
    onAplicar();
    close();
  };
  const handleEmpezarDeCero = () => {
    onEmpezarDeCero();
    close();
  };

  function upsert(condicion: QueryCondition) {
    onCondicionesChange([
      ...condiciones.filter((c) => c.fieldId !== condicion.fieldId),
      condicion,
    ]);
    setEditando(null);
  }

  function quitar(fieldId: string) {
    onCondicionesChange(condiciones.filter((c) => c.fieldId !== fieldId));
    setEditando(null);
  }

  return (
    <div className="relative">
      <button
        ref={triggerRef}
        type="button"
        onClick={() => (open ? close() : setOpen(true))}
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        aria-label={claro && count > 0 ? `Filtros, ${count} ${count === 1 ? 'aplicado' : 'aplicados'}` : undefined}
        // Marcado en azul cuando hay filtros aplicados, igual que "Periodo": antes el contador
        // era la única señal, y el azul del texto estaba puesto en reposo, sin significar nada.
        className={claro ? controlClaroCls(count > 0) : controlCls(count > 0)}
      >
        {claro ? (
          <>
            Filtros
            {count > 0 ? (
              // Insignia con el número de filtros aplicados; el nombre accesible lo dice completo.
              <span
                className="inline-flex h-5 min-w-5 items-center justify-center rounded-full bg-[color:var(--kit-azul-relleno)] px-1.5 text-xs font-bold text-white"
                data-testid="tramites-filtros-insignia"
              >
                {count}
              </span>
            ) : null}
          </>
        ) : count > 0 ? (
          `Filtros (${count})`
        ) : (
          'Filtros'
        )}
        <Icono nombre="abajo" className="h-3.5 w-3.5" />
      </button>
      {open ? (
        <div
          ref={panelRef}
          id={panelId}
          role="dialog"
          aria-label="Filtros del listado"
          className="absolute right-0 top-full z-50 mt-2 w-[22rem] rounded-[9px] border border-border bg-card p-3 shadow-[var(--kit-sombra)]"
        >
          {fieldsError ? (
            fieldsError
          ) : campoEditado ? (
            <>
              <button
                type="button"
                onClick={() => setEditando(null)}
                className="mb-2 inline-flex items-center gap-1 text-xs font-semibold text-flit-brand hover:underline"
              >
                ← Volver a los filtros
              </button>
              <ConditionEditor
                field={campoEditado}
                value={condiciones.find((c) => c.fieldId === campoEditado.id) ?? null}
                onApply={upsert}
                onRemove={() => quitar(campoEditado.id)}
                testIdPrefix={testIdPrefix}
                anchored={false}
                contieneAdmiteVarios
              />
            </>
          ) : (
            <>
              {condiciones.length > 0 ? (
                <div className="mb-2 flex flex-wrap gap-1.5 border-b border-border pb-2">
                  {condiciones.map((c) => (
                    <span
                      key={c.fieldId}
                      className="inline-flex items-center gap-1 rounded-full border border-flit-brand/40 bg-flit-brand/10 py-1 pl-3 pr-1 text-xs font-semibold text-flit-brand-ink"
                    >
                      <button
                        type="button"
                        onClick={() => setEditando(c.fieldId)}
                        className="max-w-[14rem] truncate"
                        data-testid={`${testIdPrefix}-chip-${c.fieldId}`}
                      >
                        {describeCondition(c, fields)}
                      </button>
                      <button
                        type="button"
                        onClick={() => quitar(c.fieldId)}
                        aria-label={`Quitar filtro ${c.fieldId}`}
                        className="inline-flex min-h-6 min-w-6 items-center justify-center rounded-full px-1.5 text-sm leading-none opacity-60 hover:opacity-100"
                      >
                        ×
                      </button>
                    </span>
                  ))}
                </div>
              ) : null}

              <QueryFieldPicker
                fields={fields.filter((f) => !condiciones.some((c) => c.fieldId === f.id))}
                onPick={setEditando}
                testIdPrefix={testIdPrefix}
                className="max-h-[22rem] overflow-y-auto"
              />
            </>
          )}

          {/* El pie NO se renderiza mientras se edita un campo: el editor trae su propio "Aplicar",
              que confirma LA CONDICION, y el del pie aplica EL LISTADO. Dos botones con la misma
              palabra y distinto alcance, uno encima del otro, no se pueden distinguir. Se quita
              del DOM en vez de ocultarse con clase, para que tampoco exista para un lector de
              pantalla ni sea alcanzable con el tabulador. */}
          {campoEditado && !fieldsError ? null : (
          <div className="mt-2 flex items-center justify-end gap-2 border-t border-[color:var(--di-divider)] pt-3">
            <button
              type="button"
              onClick={handleEmpezarDeCero}
              disabled={empezarDeCeroDisabled}
              // Acción de peligro de la propuesta (mismo patrón que BOTON_PELIGRO_CLS de comparendos):
              // secundario con aro de alerta y texto de error, sin rojo sólido.
              className={buttonClass({
                variant: 'secondary',
                size: 'sm',
                className:
                  'gap-1.5 border-[color:var(--di-alerta-punto)] text-[color:var(--di-danger)] hover:bg-[color:var(--di-danger-soft)]',
              })}
            >
              Empezar de cero
            </button>
            <button
              type="button"
              onClick={handleAplicar}
              className={buttonClass({ variant: 'primary', size: 'sm' })}
            >
              Aplicar
            </button>
          </div>
          )}
        </div>
      ) : null}
    </div>
  );
}

export interface TramitesFiltrosBarProps {
  rangoSobre: RangoSobre;
  onRangoSobreChange: (v: RangoSobre) => void;
  periodo: string;
  onPeriodoChange: (v: string) => void;
  rangoPropioDesde: string;
  rangoPropioHasta: string;
  onRangoPropioDesdeChange: (v: string) => void;
  onRangoPropioHastaChange: (v: string) => void;

  /** HU #12107 — el catálogo de campos filtrables que sirve el servidor. */
  queryFields: QueryField[];
  /** Condiciones en borrador dentro del panel; se aplican al listado con "Aplicar". */
  draftCondiciones: QueryCondition[];
  onDraftCondicionesChange: (condiciones: QueryCondition[]) => void;
  /** Cuántas condiciones hay APLICADAS: es lo que numera y colorea el disparador "Filtros". */
  condicionesCount: number;
  /** Distingue en las pruebas esta barra de la de Consultas. */
  filtrosTestIdPrefix: string;
  /** Aviso a pintar dentro del panel si el catálogo de campos no cargó. */
  fieldsError?: ReactNode;

  search: string;
  onSearchChange: (v: string) => void;
  /**
   * Qué se puede escribir en la caja de búsqueda. Por defecto, lo del listado del gestor. La
   * bandeja del organismo busca sobre otro conjunto —no tiene «organismo», y sí empresa cliente—
   * y prometer lo que no busca haría que el usuario diera por hecho que un término no existe.
   */
  searchPlaceholder?: string;
  searchAriaLabel?: string;

  onAplicar: () => void;
  onEmpezarDeCero: () => void;
  empezarDeCeroDisabled?: boolean;

  /** `ColumnSelector` ya montado por el contenedor — penúltimo control de la fila. */
  columnSelector: ReactNode;

  /** HU #12104 — "Exportar a Excel", el último control: actúa sobre lo que los demás acotaron. */
  exportAction?: ReactNode;

  /**
   * HU #12521 — "Carga masiva". Va junto a "Exportar" y no junto al CTA "Nuevo trámite" porque el
   * CTA es la acción principal y debe quedar sola: dos mosaicos del mismo peso compiten y ninguno
   * se lee como el camino por defecto.
   */
  bulkUploadAction?: ReactNode;

  /**
   * HU #12578 (Feature #12565) — entrada a la vista dedicada "Revocatorias". Último control de la
   * fila (después de "Carga masiva"): el contenedor (`TramitesTable`) ya decide su visibilidad por
   * rol (`isAdminCompany`, AC2) — aquí solo se pinta lo que llega.
   */
  revocationRequestsLink?: ReactNode;

  /** Botones claros con borde para Periodo y Filtros (barra rediseñada de /tramites). */
  claro?: boolean;
}

/**
 * Fila de acciones compactas: búsqueda (siempre visible) + popover "Periodo" + popover "+ Filtro"
 * + `ColumnSelector`, en ese orden. Pensada para pintarse dentro de la prop `actions` de
 * `TramitesListToolbar` — devuelve un fragmento (sin envoltorio) para que el `gap` del flex
 * contenedor separe sus hijos como si fueran hermanos directos.
 */
export function TramitesFiltrosBar({
  rangoSobre,
  onRangoSobreChange,
  periodo,
  onPeriodoChange,
  rangoPropioDesde,
  rangoPropioHasta,
  onRangoPropioDesdeChange,
  onRangoPropioHastaChange,
  queryFields,
  draftCondiciones,
  onDraftCondicionesChange,
  condicionesCount,
  filtrosTestIdPrefix,
  fieldsError,
  search,
  onSearchChange,
  // HU #12372 — el ejemplo enseña el formato del radicado (FT1-0000012) sin decir que sea lo
  // único que acepta: el número solo (12) y el prefijo a medias (ft1 12) también encuentran.
  // Búsqueda múltiple: radicado, placa o VIN separados por coma traen los que coincidan con cualquiera.
  searchPlaceholder = 'Radicado, placa o VIN · varios con coma',
  searchAriaLabel = 'Buscar trámites',
  onAplicar,
  onEmpezarDeCero,
  empezarDeCeroDisabled = false,
  columnSelector,
  exportAction,
  bulkUploadAction,
  revocationRequestsLink,
  claro = false,
}: TramitesFiltrosBarProps) {
  const ayudaId = useId();
  return (
    <>
      {/* Búsqueda: a lo ancho en celular (épica #14416); w-80 desde sm y w-96 desde xl (kit). */}
      <div className="relative w-full sm:w-80 sm:shrink-0 xl:w-96">
        <Icono nombre="buscar" className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-flit-brand" />
        <input
          type="search"
          aria-label={searchAriaLabel}
          value={search}
          onChange={(e) => onSearchChange(e.target.value)}
          placeholder={searchPlaceholder}
          title={BUSQUEDA_AYUDA}
          aria-describedby={ayudaId}
          className={`${INPUT_CLS} w-full pl-9`}
        />
        <span id={ayudaId} className="sr-only">
          {BUSQUEDA_AYUDA}
        </span>
      </div>

      <PeriodoPopover
        rangoSobre={rangoSobre}
        onRangoSobreChange={onRangoSobreChange}
        periodo={periodo}
        onPeriodoChange={onPeriodoChange}
        rangoPropioDesde={rangoPropioDesde}
        rangoPropioHasta={rangoPropioHasta}
        onRangoPropioDesdeChange={onRangoPropioDesdeChange}
        onRangoPropioHastaChange={onRangoPropioHastaChange}
        onAplicar={onAplicar}
        claro={claro}
      />

      <FiltroEspecificoPopover
        fields={queryFields}
        condiciones={draftCondiciones}
        onCondicionesChange={onDraftCondicionesChange}
        condicionesCount={condicionesCount}
        onAplicar={onAplicar}
        onEmpezarDeCero={onEmpezarDeCero}
        empezarDeCeroDisabled={empezarDeCeroDisabled}
        testIdPrefix={filtrosTestIdPrefix}
        fieldsError={fieldsError}
        claro={claro}
      />

      {columnSelector}
      {exportAction}
      {bulkUploadAction}
      {revocationRequestsLink}
    </>
  );
}

export interface TramitesFiltrosChipsProps {
  periodo: string;
  onQuitarPeriodo: () => void;
  /** HU #12107 — condiciones APLICADAS (no el borrador): la tira dice qué está filtrando ahora. */
  condiciones: QueryCondition[];
  /** El catálogo, para leer la etiqueta del campo y de sus opciones en vez del identificador. */
  fields: QueryField[];
  onQuitarCondicion: (fieldId: string) => void;
  /** «Limpiar todo» al final de la tira (opcional; se pasa tal cual a `FiltrosChipsTira`). */
  onLimpiarTodo?: () => void;
}

/**
 * Tira de chips de lo que está filtrando AHORA MISMO.
 *
 * <p>Muestra lo aplicado, no el borrador: un chip que anuncia un filtro que todavía no se ha
 * pulsado «Aplicar» diría que la tabla está acotada cuando no lo está.</p>
 *
 * <p>El texto de cada condición lo arma `describeCondition`, el mismo de Consultas, para que una
 * condición se lea igual en las dos pantallas — incluido el resumen «3 valores» cuando se pegó una
 * lista larga, que dentro de un chip es lo único legible.</p>
 */
export function TramitesFiltrosChips({
  periodo,
  onQuitarPeriodo,
  condiciones,
  fields,
  onQuitarCondicion,
  onLimpiarTodo,
}: TramitesFiltrosChipsProps) {
  return (
    <FiltrosChipsTira
      periodo={periodo}
      onQuitarPeriodo={onQuitarPeriodo}
      chips={condiciones.map((c) => ({ key: c.fieldId, label: describeCondition(c, fields) }))}
      onQuitarChip={onQuitarCondicion}
      onLimpiarTodo={onLimpiarTodo}
    />
  );
}

export interface FiltrosChipsTiraProps {
  periodo: string;
  onQuitarPeriodo: () => void;
  /** Un chip por filtro APLICADO, ya rotulado por quien conoce su catálogo. */
  chips: readonly { key: string; label: string }[];
  onQuitarChip: (key: string) => void;
  /**
   * «Limpiar todo» al final de la tira (HU #12707). Opcional: Trámites no lo pinta porque ya ofrece
   * «Empezar de cero» dentro del panel de filtros.
   */
  onLimpiarTodo?: () => void;
}

/**
 * La tira de chips en sí, independiente del catálogo de filtros: Trámites la alimenta con las
 * condiciones de la gramática de Consultas y Validación de Identidad con las suyas (HU #12707), y
 * así las dos pantallas pintan exactamente la misma tira.
 */
export function FiltrosChipsTira({ periodo, onQuitarPeriodo, chips, onQuitarChip, onLimpiarTodo }: FiltrosChipsTiraProps) {
  const periodoActivo = periodo !== 'Sin periodo';

  if (!periodoActivo && chips.length === 0) return null;

  return (
    <div className="mt-2 flex flex-wrap items-center gap-2">
      {periodoActivo ? (
        <span className="flex items-center gap-1.5 rounded-full bg-[var(--badge-info-bg)] px-2.5 py-1 text-xs font-semibold text-flit-brand-ink">
          {periodo}
          <button
            type="button"
            onClick={onQuitarPeriodo}
            aria-label="Quitar filtro de periodo"
            className="inline-flex min-h-6 min-w-6 items-center justify-center rounded-full transition hover:opacity-70 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          >
            <Icono nombre="cerrar" className="h-3 w-3" />
          </button>
        </span>
      ) : null}
      {chips.map((chip) => (
        <span
          key={chip.key}
          className="flex items-center gap-1.5 rounded-full border border-flit-brand px-2.5 py-1 text-xs font-semibold text-flit-brand-ink"
        >
          {chip.label}
          <button
            type="button"
            onClick={() => onQuitarChip(chip.key)}
            aria-label={`Quitar filtro ${chip.label}`}
            className="inline-flex min-h-6 min-w-6 items-center justify-center rounded-full transition hover:opacity-70 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          >
            <Icono nombre="cerrar" className="h-3 w-3" />
          </button>
        </span>
      ))}
      {onLimpiarTodo ? (
        <button
          type="button"
          onClick={onLimpiarTodo}
          className="min-h-6 rounded-full px-2 py-1 text-xs font-semibold text-muted-foreground underline-offset-2 transition hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
        >
          Limpiar todo
        </button>
      ) : null}
    </div>
  );
}
