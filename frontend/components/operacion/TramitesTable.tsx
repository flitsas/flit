'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { formatFechaHora } from '@/lib/format/date';
import { useRouter } from 'next/navigation';
import { ArrowUpDown } from "lucide-react";
import { Icono } from "@flit/ui/Icono";
import { PAGINACION_SELECT_CLS } from "@flit/ui/Pagination";
import { iconoComo } from "@flit/ui/iconoComo";
import { tramitesClient } from '@/lib/api/tramites-client';
import { getToken } from '@/lib/api/client';
import { COPY } from '@/lib/copy/copy-catalog';
import {
  canDescargarConsolidadosMasivo,
  decodeJwtPayload,
  isSuperAdmin,
  LOG_QX_READ_PERMISSION,
} from '@/lib/auth/jwt';
import { useSeleccionLote, type ModeloSeleccionLote } from '@/hooks/useSeleccionLote';
import { BarraSeleccionLote, CasillaFilaLote } from './BarraSeleccionLote';
import { BotonCargarDocumentos } from './BotonCargarDocumentos';
import { useSenalesCargaDocumentos } from '@/components/shared/CargaDocumentosTracker';
import { canCargarDocumentosMasivo } from '@/lib/tramites/carga-documentos/permisos';
import type { TramiteMarcado } from '@/lib/tramites/carga-documentos/tipos';
import { BotonDescargaMasivaZip } from './DescargaMasivaConfirmModal';
import { useMostrarLoteDescarga } from '@/components/shared/LoteDescargaTracker';
import type { LoteConsolidados, TipoDocumentoLote } from '@/lib/api/types-consolidado-lotes';
import { consolidadoLotesClient } from '@/lib/api/consolidado-lotes-client';
import { usePermissions } from '@/hooks/usePermissions';
import { ENVIO_OT_MASIVO_PERMISSION, ENVIO_OT_MASIVO_RUTA } from '@/lib/tramites/envio-ot-masivo/permisos';
import { useFamilyAccess } from '@/hooks/useFamilyAccess';
import {
  ETIQUETA_CLIENTE_HIJO,
  ETIQUETA_CLIENTE_PROPIO,
  ETIQUETA_SOLO_CONSULTA,
  isNetworkReadOnly,
  textoExcluidosRed,
} from '@/lib/tramites/network-scope';
import {
  NOTA_PAUSA_MODO_FILTRO,
  accionPausaLote,
  partirSeleccionParaPausa,
  pausaLoteDisponibleEnModo,
  seleccionTieneBorradorIct,
  textoExcluidosNoIct,
} from '@/lib/tramites/pausa-lote';
import { TramitesListToolbar } from './TramitesListToolbar';
import { SoatSoporteAsignado } from './SoatSoporteAsignado';
import { ImpuestoSoporteAsignado } from './ImpuestoSoporteAsignado';
import { ImpuestoDepartamentalCheck, useImpuestoPagadoPorFlito } from './ImpuestoDepartamentalCheck';
import { esErrorFirmaPendiente, mensajeFirmaPendiente } from '@/lib/tramites/firma-pendiente';
import { CarLoaderModal } from '@/components/atom/CarLoader';
import { PopoverFlotante } from '@/components/shared/PopoverFlotante';
import {
  TramitesFiltrosBar,
  TramitesFiltrosChips,
  rangoDePeriodo,
  type RangoSobre,
} from './TramitesFiltrosBar';
import {
  ESTADOS_TRAMITE,
  ESTADO_ICONO,
  type EstadoTramite,
  FILTRO_RECHAZADO_PREASIGNACION,
  estadoChipClass,
  estadoChipStyle,
  estadoLabel,
  estadoLabelConOrigen,
  esRechazadoDesdePreasignacion,
  type EstadoFiltro,
  revocationRequestListColor,
  revocationRequestListLabel,
} from '@/lib/tramites/estados';
import { Placa } from '@flit/ui/Placa';
import { buttonClass } from '@flit/ui/Button';
import {
  DIALOGO_FRANJA,
  DIALOGO_FRANJA_CIRCULO,
  DIALOGO_FRANJA_TITULO,
  DIALOGO_PANEL,
  DIALOGO_VELO,
} from './dialogo-propio';
import {
  TRAMITES_COLUMNS,
  applyNetworkScopeColumns,
  TRAMITES_COLUMN_KEYS,
  applyTodosYMatriculasColumns,
  selectableColumnsFor,
  TRAMITES_TODOS_Y_MATRICULAS_KEYS,
  TRAMITES_COLUMNS_ADDED_SINCE_LEGACY,
  TRAMITES_COLUMNS_RESHOWN_ONCE,
  DEFAULT_TRAMITES_VISIBLE_COLUMNS,
  buildTramitesGridLayout,
  buildTramitesColWidths,
  tramitesSortOptions,
  type TramitesColumnDef,
  type TramitesGridLayout,
} from '@/lib/tramites/tramites-table-columns';
import type { QueryCondition, QueryField } from '@/lib/api/queries';
import { buildWorkbook, type DataColumn } from '@/components/consultas/columns';
import { download, EXPORT_BATCH_SIZE, exportarPorLotes } from '@/components/consultas/export';
import { XLSX_MIME } from '@/lib/xlsx';
import { nombreArchivoTramites, selloDeArchivo } from './tramites-export';
import { tramitesExportFields } from '@/lib/tramites/tramites-table-columns';
import {
  FIRMA_TEXTO,
  firmaTexto,
  parteConIdentidadVencida,
  IDENTIDAD_VENCIDA_LABEL,
  digitoPlacaLabelDeFila,
  FUENTE_LABEL,
  marcasDe,
  quipuxMarca,
  stepLabel,
  tramiteLabel,
  vehiculo,
} from '@/lib/tramites/tramites-row-labels';
import { useUiPreferences } from '@/hooks/useUiPreferences';
import { useNetworkScope } from '@/hooks/useNetworkScope';
import { useEsMovil } from '@/hooks/useEsMovil';
import { useDocumentosRed } from '@/hooks/useDocumentosRed';
import { NetworkScopeSelector } from './NetworkScopeSelector';
import { useNavigableModules } from '@/hooks/useNavigableModules';
import { controlClaroCls } from './tramites-control-styles';
import type { TotalesFamilia } from './FamiliaTabs';
import { StatusBadge } from '@/components/atom/StatusBadge';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
  TABLA_TARJETA_640_CLS,
} from '@/components/atom/table-styles';
import { PageNav } from '@/components/atom/PageNav';
import { TAMANOS_DE_PAGINA, useTamanoDePagina } from '@/components/atom/usePaginacion';
import { Modal } from '@/components/atom/Modal';
import { ActionsMenu, type ActionsMenuItem } from '@/components/atom/ActionsMenu';
import { ColumnSelector } from '@/components/atom/ColumnSelector';
import { COLUMN_RESIZE_MIN_PX, ColumnResizeHandle, useColumnWidths, type ColumnWidthsState } from '@/components/atom/ColumnResizeHandle';
import { ModuleTitle } from '@/components/atom/modules/ModuleTitle';
import { InlineAlert } from '@/components/atom/InlineAlert';
import { MotivoRechazoCelda } from '@/components/shared/MotivoRechazoCelda';
import { EstadoFunnel } from './EstadoFunnel';
import { panelesDeEstado } from '@/lib/tramites/panelesEstado';
import { ATAJOS_GESTOR, atajoGestor, type AtajoGestor } from '@/lib/tramites/busquedaRapida';
import { BusquedaRapidaAcordeon } from './BusquedaRapidaAcordeon';
import { AvisoHayCambios } from './AvisoHayCambios';
import { useSondeoDeConteos } from '@/hooks/useSondeoDeConteos';
import {
  AttachmentPreview,
  TramiteDocumentosModal,
  useAttachmentPreview,
} from './TramiteDocumentosModal';
import {
  TramiteDetalleModal,
  type TramiteDetalleInitialPanel,
} from './TramiteDetalleModal';

/** HU #12726 (C.2) — opciones al abrir el modal de detalle desde la fila. */
export type OpenDetalleOptions = { panel?: TramiteDetalleInitialPanel };
import { TramiteTrackingModal } from './TramiteTrackingModal';
import { useAdminTramiteAcciones } from './AdminTramiteAcciones';
import type {
  ActorListado,
  BiometricParte,
  FirmaParteEstado,
  InstanceStatus,
  InstanceSummary,
  ListInstancesParams,
  WizardModalidad,
} from '@/lib/api/types/procedure-runtime';
import type { ProcedureFamily } from '@/lib/api/types/procedure-parametrization';
import { IdentidadParteTrackingModal, type ActorTracking } from './IdentidadParteTrackingModal';
import { ETIQUETA_PUNTO_CLS, etiquetaKit } from "@flit/ui/StatusBadge";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";

/** Íconos del kit que se pasan como componente; fuera del render para que sean estables. */
const ICONO_ARCHIVO = iconoComo("archivo");
const ICONO_ARCHIVO_SUBIR = iconoComo("archivo-subir");
const ICONO_AVANCE = iconoComo("avance");
const ICONO_ABAJO = iconoComo("abajo");
const ICONO_ARRIBA = iconoComo("arriba");
const ICONO_CHECK = iconoComo("check");
const ICONO_DOCUMENTO = iconoComo("documento");
const ICONO_OJO = iconoComo("ojo");
const ICONO_PAUSA = iconoComo("pausa");
const ICONO_RELOJ = iconoComo("reloj");

/** Tope del camino filtrado del backend (mismo MaxItems del API). */
const SERVER_LIST_TAKE = 200;

/**
 * Track A — vista completa del listado de "Trámites en curso": toolbar de
 * filtros (búsqueda + modalidad + estado) + tabla. Lista las instancias del
 * tenant (GET /instances) y filtra client-side sobre el array (máx ~200 del
 * backend). Cada fila navega al wizard de la instancia; las acciones explícitas
 * (Continuar/Ver) llevan al mismo destino. Se refresca al montar, al pulsar
 * Actualizar y cada vez que cambia `refreshKey`.
 */

/** Nombre visible de cada columna, para el `data-label` de las tarjetas en celular. */
const ETIQUETA_COLUMNA: Record<string, string> = Object.fromEntries(
  TRAMITES_COLUMNS.map((c) => [c.key, c.label]),
);

// N 03 (RF01) — chip de estado de negocio en español; labels/colores desde la fuente única
// lib/tramites/estados.ts (fallback titlecase para valores desconocidos). ADR-0059: un rechazo
// desde la cola de placa se distingue en el label («Rechazado preasignación») sin cambiar el color.
const estadoChip = (
  estado: InstanceStatus,
  rejectedFrom: string | null | undefined,
): { label: string; bg: string; color: string; border: string } => {
  const style = estadoChipStyle(estado);
  return {
    label: estadoLabelConOrigen(estado, rejectedFrom),
    bg: style.bg,
    color: style.color,
    border: style.border,
  };
};

type Chip = { label: string; bg: string; color: string; border: string };

/**
 * HU #11668 — ayuda del chip de identidad del listado.
 *
 * <p><b>Qué acredita.</b> Desde la HU #11667 la ruta de LOTE que alimenta estos chips acredita
 * también por firma del baúl, no solo por validación biométrica. El gestor que veía «Identidad
 * validada» iba a buscar un certificado de validación que, cuando la acreditación viene del baúl,
 * no existe.</p>
 *
 * <p><b>Qué NO dice el resumen del listado.</b> El origen concreto de cada parte no viaja en
 * <c>InstanceSummary</c>: la fila trae el estado agregado (<c>identityValidationStatus</c>) y la
 * acreditación por parte (<c>firmaVendedorEstado</c> / <c>firmaCompradorEstado</c>), y ninguno de
 * los dos distingue biométrica de baúl — los dos caminos producen exactamente el mismo valor. Por
 * eso la ayuda nombra las DOS vías posibles y remite al trámite, en vez de afirmar una que la fila
 * no puede saber. Inventar aquí el origen sería peor que no decirlo.</p>
 */
const AYUDA_ORIGEN =
  'La identidad puede quedar acreditada por validación biométrica o por la firma del baúl de la parte; cuando la acredita el baúl no hay certificado de validación que descargar. Abre el trámite para ver el origen de cada parte.';

/**
 * HU #11668 — alcance de los estados no terminales. La acreditación aprobada se resuelve por
 * persona (identidad vigente de cualquier trámite del tenant, o firma del baúl), pero «en proceso»
 * y «rechazado» salen únicamente de las validaciones de ESTE trámite: las claves en lote solo
 * traen identidades aprobadas y vigentes.
 */
const AYUDA_NO_TERMINALES =
  'Los estados en curso y rechazado se calculan solo con las validaciones propias de este trámite.';

/**
 * HU #10350 (AC3) — chip de estado async para borradores FINALIZADOS (draft + draftFinalizedAt). El
 * trámite cerró la captura y espera la validación de identidad del cliente; la firma se procesa sola
 * al aprobarse. Precedencia: rechazo → aprobado (firma pendiente / listo para radicar) → pendiente de
 * validación. Devuelve además `ready` cuando ya se puede radicar (identidad aprobada + gates), para que
 * la acción de la fila pase de "Continuar" a "Radicar". Null si no es un borrador finalizado (chip base).
 */
function asyncStatus(item: InstanceSummary): { chip: Chip; ready: boolean; ayuda: string } | null {
  if (item.estado !== 'borrador' || !item.draftFinalizedAt) return null;
  const idv = item.identityValidationStatus;

  if (idv === 'rechazado') {
    return {
      chip: { label: 'Validación rechazada', bg: 'var(--badge-danger-bg)', color: 'var(--destructive)', border: 'var(--badge-danger-border)' },
      ready: false,
      ayuda: AYUDA_NO_TERMINALES,
    };
  }

  // Bug #15279 — la identidad estuvo aprobada pero venció: ni «validada» ni «lista para radicar».
  if (item.identidadVencida) {
    return {
      chip: { label: IDENTIDAD_VENCIDA_LABEL, bg: 'var(--badge-warning-bg)', color: 'var(--badge-warning-fg)', border: 'var(--badge-warning-border)' },
      ready: false,
      ayuda: 'La identidad aprobada venció y el trámite quedó sin firma. Usa «Reenviar validación».',
    };
  }

  if (idv === 'aprobado') {
    // HU #11668 — los tres chips de esta rama nacen de una identidad ACREDITADA, que desde la
    // HU #11667 puede venir de la biométrica o del baúl: los tres llevan la ayuda del origen.
    const ayuda = `${AYUDA_ORIGEN} ${AYUDA_NO_TERMINALES}`;
    if (item.signaturePending) {
      return {
        chip: { label: 'Pendiente firma', bg: 'var(--badge-purple-bg)', color: 'var(--badge-purple-fg)', border: 'var(--badge-purple-border)' },
        ready: false,
        ayuda,
      };
    }
    if (item.canSubmit) {
      return {
        chip: { label: 'Listo para radicar', bg: 'var(--badge-success-bg)', color: 'var(--flit-success-ink)', border: 'var(--badge-success-border)' },
        ready: true,
        ayuda,
      };
    }
    return {
      chip: { label: 'Identidad validada', bg: 'var(--badge-success-bg)', color: 'var(--flit-success-ink)', border: 'var(--badge-success-border)' },
      ready: false,
      ayuda,
    };
  }

  // en_proceso | enviado | null (sin iniciar) → esperando la validación del cliente.
  return {
    chip: { label: 'Pendiente validación', bg: 'var(--badge-warning-bg)', color: 'var(--badge-warning-fg)', border: 'var(--badge-warning-border)' },
    ready: false,
    ayuda: AYUDA_NO_TERMINALES,
  };
}

/**
 * HU #11668 — chip de identidad con su ayuda. El chip en sí es el mismo `StatusBadge` de siempre
 * (mismo texto, mismo nombre accesible): lo que se agrega es un envoltorio ALCANZABLE POR TECLADO
 * que expone la ayuda como descripción (`aria-describedby`) y la muestra al enfocar o al pasar el
 * puntero — el mismo patrón del indicador de OCR del checklist de documentos.
 *
 * El envoltorio no es un botón: no hay acción que ejecutar, solo información. Por eso tampoco
 * intercepta el clic de la fila, que sigue abriendo el trámite.
 */
function IdentidadChip({ chip, ayuda, tipId }: { chip: Chip; ayuda: string; tipId: string }) {
  const [tipOpen, setTipOpen] = useState(false);
  return (
    <span className="relative inline-flex">
      <span
        tabIndex={0}
        aria-describedby={tipOpen ? tipId : undefined}
        className="inline-flex rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
        onMouseEnter={() => setTipOpen(true)}
        onMouseLeave={() => setTipOpen(false)}
        onFocus={() => setTipOpen(true)}
        onBlur={() => setTipOpen(false)}
        // Táctil (iOS no emite mouseenter): el toque abre y un segundo toque cierra. Va en pointerdown,
        // antes del focus, para que el focus del mismo toque no lo vuelva a cerrar.
        onPointerDown={(e) => {
          if (e.pointerType !== 'mouse') setTipOpen((abierto) => !abierto);
        }}
      >
        <StatusBadge label={chip.label} bg={chip.bg} color={chip.color} border={chip.border} />
      </span>
      {tipOpen ? (
        <span
          id={tipId}
          role="tooltip"
          className="absolute left-0 top-full z-30 mt-1.5 w-64 rounded-xl border bg-card p-2.5 text-left text-xs leading-snug text-foreground shadow-[var(--kit-sombra)]"
          style={{ borderColor: 'var(--border)' }}
        >
          {ayuda}
        </span>
      ) : null}
    </span>
  );
}

// Epica #12552 — formato unico de instante: DD/MM/YYYY HH:mm en hora de Colombia.
// Sustituye el criterio de la HU #11018 (AÑO/MES/DIA sin hora) por decision del negocio.
function shortDate(iso: string): string {
  return formatFechaHora(iso);
}

// Selector de columnas — el ancho/orden de cada columna vive en TRAMITES_COLUMNS
// (lib/tramites/tramites-table-columns.ts); `buildTramitesGridLayout` calcula el
// `gridTemplateColumns` (Selección + visibles + Acciones) UNA sola vez a partir de las columnas
// visibles, y tanto la cabecera como cada fila lo reciben ya calculado: quedan alineadas por
// construcción sin importar cuántas columnas se oculten.

/**
 * HU #12188 — la tabla pagina contra el servidor: antes hacía UNA llamada de 200 filas y paginaba
 * en memoria, así que la búsqueda filtraba sobre esas 200 y devolvía «sin resultados» para trámites
 * que sí existen. Los tamaños ofrecidos y el recuerdo por sesión son los ESTÁNDAR de toda tabla
 * (`TAMANOS_DE_PAGINA` / `useTamanoDePagina`, HU #13916 y #13917).
 */
const CLAVE_TABLA = 'tramites.lista';

interface TramitesTableProps {
  /** Cambia (incrementa) para forzar un refetch — p. ej. al volver del wizard. */
  refreshKey?: number;
  /**
   * Entra al asistente de un trámite nuevo, SIN modalidad: el tipo se elige dentro del paso 1,
   * como en el diseño. Antes esta vista decidía la modalidad en un diálogo previo.
   */
  onNewTramite?: () => void;

  /** HU #12521 — abre el modal de carga masiva por Excel. */
  onBulkUpload?: () => void;
}

export function TramitesTable({ refreshKey = 0, onNewTramite, onBulkUpload }: TramitesTableProps) {
  const router = useRouter();
  // HU #13665 — Ver / Crear por familia: pestañas visibles y botón «Nuevo trámite».
  const familyAccess = useFamilyAccess();
  const puedeCrearAlguna = familyAccess.creatable.length > 0;
  // HU #14910 — acción «Cambio masivo a entregado» (slug propio del claim `permissions`).
  // El SuperAdmin pasa por bypass en el backend y su JWT no trae el slug (AC9).
  const permisosCambioMasivo = usePermissions();
  const puedeCambioMasivo =
    permisosCambioMasivo.isSuperAdmin || permisosCambioMasivo.permissions.includes(ENVIO_OT_MASIVO_PERMISSION);
  const [items, setItems] = useState<InstanceSummary[]>([]);
  /** Conteo por estado del UNIVERSO filtrado — lo sirve el backend, no se deriva de `items`. */
  const [estadoCounts, setEstadoCounts] = useState<Record<string, number>>({});
  // Totales de las pestañas de familia. `null` = sin dato (cargando, fallo o backend sin la ruta): pestañas sin números.
  const [familiaTotales, setFamiliaTotales] = useState<TotalesFamilia | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  /** Bloqueo de creación por modalidad (config compañía → Trámites). */
  const [blockNew, setBlockNew] = useState<{ matricula: boolean; traspaso: boolean }>({
    matricula: false,
    traspaso: false,
  });

  // Lo que el gestor está tecleando, y lo que ya se le pidió al servidor.
  const [search, setSearch] = useState('');
  /**
   * HU #12188 — el texto que de verdad viaja en la consulta, con un respiro tras la última tecla.
   *
   * <p>La búsqueda dejó de resolverse en el navegador, así que cada tecla sería una consulta: para
   * escribir «KYU631» irían seis, y las cinco primeras se descartan al llegar. El respiro no es una
   * optimización cosmética — sin él, la respuesta de una búsqueda a medias puede llegar DESPUÉS de
   * la completa y pintar un resultado que ya no corresponde a lo que se ve en el campo.</p>
   */
  const [busquedaAplicada, setBusquedaAplicada] = useState('');
  // Selector de modalidad del botón general "Nuevo trámite". La modalidad elegida se guarda
  // aparte del filtro `modalidad` del listado: son cosas distintas (crear vs filtrar).
  // ADR-0050 — el campo `modalidad` de la fila transporta ya la FAMILIA del tipo.
  const [modalidad, setModalidad] = useState<'' | ProcedureFamily>('');
  // ADR-0059 — además de los estados reales, la tira ofrece «Rechazado preasignación», un
  // pseudo-estado que el servidor traduce a rechazado + rejectedFrom = preasignacion.
  const [estado, setEstado] = useState<'' | EstadoFiltro>('');
  /** Epic #12686 (HU #12806) — atajo de la búsqueda rápida; vacío = ninguno. */
  const [atajo, setAtajo] = useState<'' | AtajoGestor>('');
  /** Epic #12686 (HU #12808) — el sondeo vio un conteo distinto al de la tabla. */
  const [hayCambios, setHayCambios] = useState(false);
  // #1 — Filtro por compañía, solo relevante para el SuperAdmin (ve todas las empresas).
  // HU #10536 — filtro "solo prioritarios".
  const [soloPrioritarios, setSoloPrioritarios] = useState(false);

  // Filtros server-side (mismo contrato que GET /instances). Borrador del form → se aplican
  // solo con "Aplicar filtros"; el sort sí recarga de inmediato al clic en cabecera.
  /**
   * HU #12107 — condiciones de la gramática de Consultas. Sustituyen a los siete filtros sueltos
   * (placa, vendedor, comprador, gestor, firmado, organismo, tipo), cada uno con su propio estado y
   * su propio input: aquellos solo sabían preguntar «contiene» y añadir un campo obligaba a tocar
   * cuatro sitios. Se conserva la separación borrador/aplicado que ya tenía la pantalla.
   */
  const [draftCondiciones, setDraftCondiciones] = useState<QueryCondition[]>([]);
  const [appliedCondiciones, setAppliedCondiciones] = useState<QueryCondition[]>([]);
  /** Catálogo servido por el backend: un campo nuevo aparece sin desplegar frontend. */
  const [queryFields, setQueryFields] = useState<QueryField[]>([]);
  const [fieldsError, setFieldsError] = useState(false);
  const [fieldsKey, setFieldsKey] = useState(0);
  // "Rango sobre" + "Periodo" reemplazan a los 4 inputs de fecha sueltos: el usuario elige a qué
  // campo apunta el rango (creación o actualización) y un periodo predefinido — o "Rango propio"
  // con fechas propias. `rangoDePeriodo` (TramitesFiltrosBar) hace la conversión a
  // createdFrom/createdTo o updatedFrom/updatedTo al pulsar "Aplicar filtros".
  const [rangoSobre, setRangoSobre] = useState<RangoSobre>('created');
  const [periodo, setPeriodo] = useState('Sin periodo');
  const [rangoPropioDesde, setRangoPropioDesde] = useState('');
  const [rangoPropioHasta, setRangoPropioHasta] = useState('');
  const [appliedCreatedFrom, setAppliedCreatedFrom] = useState('');
  const [appliedCreatedTo, setAppliedCreatedTo] = useState('');
  const [appliedUpdatedFrom, setAppliedUpdatedFrom] = useState('');
  const [appliedUpdatedTo, setAppliedUpdatedTo] = useState('');
  const [sortBy, setSortBy] = useState('');
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('desc');

  // Selector de columnas: persiste qué columnas ve el usuario (scope "tramites.columns"). Degrada
  // con elegancia — si la preferencia no carga o falla al guardar, la tabla sigue con el default
  // compacto (el hook nunca deja la tabla en blanco ni bloquea su render).
  const {
    visible: visibleColumns,
    saving: savingColumns,
    setVisible: setVisibleColumns,
    order: columnOrder,
    setOrder: setColumnOrder,
    reset: resetColumns,
    widths: savedWidths,
    setWidth: setSavedWidth,
    resetWidth: resetSavedWidth,
  } = useUiPreferences('tramites.columns', DEFAULT_TRAMITES_VISIBLE_COLUMNS, {
    catalog: TRAMITES_COLUMN_KEYS,
    addedSinceLegacy: TRAMITES_COLUMNS_ADDED_SINCE_LEGACY,
    reshowOnce: TRAMITES_COLUMNS_RESHOWN_ONCE,
  });
  // Solo reservar la pista del checkbox cuando haya borradores ICT seleccionables; si no, ese
  // hueco vacío se veía como “espacio muerto” al inicio de Radicado.
  // HU #13380 — con el permiso de descarga masiva la pista existe siempre: cada fila lleva casilla.
  const [puedeLote, setPuedeLote] = useState(false);
  // Épica #14676 (HU 5.1) — con el permiso de adjuntar documentos también hay casillas y barra, para
  // «Cargar documentos». Es aditivo: solo suma una condición; la descarga y la pausa siguen con las suyas.
  const [puedeCargarDocs, setPuedeCargarDocs] = useState(false);
  const includeSelectColumn = useMemo(
    () => puedeLote || puedeCargarDocs || items.some((it) => it.origin === 'ict' && it.estado === 'borrador'),
    [items, puedeLote, puedeCargarDocs],
  );
  /**
   * Columnas realmente pintadas = preferencia del usuario menos las que no aplican al tipo de
   * trámite filtrado. Hoy solo aplica a "Propietario / vendedor": la matrícula inicial no tiene
   * vendedor, así que en esa pestaña la columna sobra. En "Todos" SÍ se muestra, porque la lista
   * mezcla ambas modalidades y el dato existe para una parte de las filas.
   *
   * Es un cálculo derivado: NO se toca la preferencia guardada, así que al volver a "Todos" o a
   * "Traspaso" la columna reaparece sin que el usuario tenga que reactivarla.
   */
  /**
   * HU #12363 — alcance de lectura de la cabeza de red (propio | toda la red | un hijo). Para quien
   * no es cabeza el hook no hace ninguna llamada y `networkActive` es siempre falso: la tabla hace
   * exactamente las mismas llamadas que hoy (AC1).
   */
  const red = useNetworkScope();
  const { networkActive, ready: alcanceListo } = red;
  const childTenantId = networkActive ? red.scope.childTenantId : undefined;
  // HU #14744 — «Dígito de placa» se ofrece en «Todos» (modalidad vacía) y «Matrículas».
  const digitoPlacaEnAlcance = modalidad === '' || modalidad === 'MATRICULAS';
  const effectiveColumns = useMemo(() => {
    // HU #12363 — «Cliente» entra SOLO con el alcance de red y sale con cualquier otro (aunque una
    // preferencia guardada la trajera): la manda el alcance, no el selector de columnas.
    const conAlcance = applyTodosYMatriculasColumns(
      applyNetworkScopeColumns(visibleColumns, networkActive),
      digitoPlacaEnAlcance,
    );
    // En matrículas el titular es el comprador y la columna 'propietario' sale vacía.
    return modalidad === 'MATRICULAS' ? conAlcance.filter((k) => k !== 'propietario') : conAlcance;
  }, [visibleColumns, modalidad, networkActive, digitoPlacaEnAlcance]);
  /**
   * ¿El gestor cambió las columnas respecto al default? Es lo que marca "Columnas" en azul, con el
   * mismo criterio que "Periodo" y "+ Filtro": el azul dice "aquí hay algo aplicado". Antes el
   * botón venía azul de fábrica y el color no distinguía nada.
   */
  const columnasPersonalizadas = useMemo(() => {
    const actual = [...visibleColumns].sort();
    const porDefecto = [...DEFAULT_TRAMITES_VISIBLE_COLUMNS].sort();
    return (
      actual.length !== porDefecto.length || actual.some((k, i) => k !== porDefecto[i])
    );
  }, [visibleColumns]);

  // HU #14741 — anchos que el usuario fijó arrastrando el borde de la cabecera (solo de columnas que existen).
  const columnWidths = useColumnWidths(savedWidths, TRAMITES_COLUMN_KEYS, setSavedWidth, resetSavedWidth);
  const gridLayout = useMemo(
    () => buildTramitesGridLayout(effectiveColumns, { includeSelectColumn, widths: columnWidths.widths }),
    [effectiveColumns, includeSelectColumn, columnWidths.widths],
  );

  // #1 — ¿el caller es SuperAdmin? Determina la columna/filtro Compañía y si al abrir un trámite
  // se pasa el tenant de la fila (?t=) para poder verlo aunque sea de otra empresa. Se resuelve del
  // JWT en cliente tras montar (getToken lee la cookie), por eso vive en estado, no en el render SSR.
  const [isAdmin, setIsAdmin] = useState(false);
  useEffect(() => {
    const payload = decodeJwtPayload(getToken());
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setIsAdmin(isSuperAdmin(payload));
    setPuedeLote(canDescargarConsolidadosMasivo(payload));
    setPuedeCargarDocs(canCargarDocumentosMasivo(payload));
  }, []);
  /**
   * HU #12362 — tenant del usuario, con el que `isNetworkReadOnly` decide si una fila es de un
   * cliente hijo (modo consulta). Para el SuperAdmin va en `null` a propósito: ve trámites de
   * todas las compañías y ninguno es «de la red»; su alcance lo pone el servidor por rol. Un
   * cliente sin jerarquía solo recibe filas de su propio tenant, así que para él nunca se activa.
   */
  const { tenantId: tenantDelUsuario, isSuperAdmin: esSuperAdmin } = usePermissions();
  const currentTenantId = esSuperAdmin ? null : tenantDelUsuario;

  // Epic #12686 (HU #12802) — tarjetas de la tira según perspectiva y familia. El administrador de
  // una compañía y la vista de red son perspectiva de gestor: solo el SuperAdmin ve Preparado.
  const perspectivaPaneles = esSuperAdmin ? 'superadmin' : 'gestor';
  const panelesVisibles = useMemo(
    () => panelesDeEstado(perspectivaPaneles, modalidad),
    [perspectivaPaneles, modalidad],
  );

  // HU #11054 / HU #11055 — consulta de documentos desde el listado, sin abrir el wizard. Se guarda
  // el trámite elegido (no solo su id) porque el panel se titula con el radicado y el SuperAdmin
  // necesita el tenant de la fila.
  const [docsTramite, setDocsTramite] = useState<InstanceSummary | null>(null);
  const [consolidadoTramite, setConsolidadoTramite] = useState<InstanceSummary | null>(null);
  // Frente C, etapa 1 — modal de detalle para trámites YA RADICADOS (estado ≠ 'borrador'). El
  // borrador sigue navegando al asistente; ver `TramiteRow.handleOpen`.
  const [detalleTramite, setDetalleTramite] = useState<InstanceSummary | null>(null);
  const [detalleInitialPanel, setDetalleInitialPanel] =
    useState<TramiteDetalleInitialPanel | null>(null);
  /** Ola muro-gestor (A-23) — `?hilo=` del enlace del correo: pestaña de mensajes al abrir el detalle. */
  const [detalleInitialHilo, setDetalleInitialHilo] = useState<string | null>(null);
  const abrirDetalle = useCallback((item: InstanceSummary, opts?: OpenDetalleOptions) => {
    setDetalleTramite(item);
    setDetalleInitialPanel(opts?.panel ?? null);
    setDetalleInitialHilo(null);
  }, []);
  /** HU #12362 — el detalle abierto es de un cliente hijo: solo consulta. */
  const detalleConsulta = isNetworkReadOnly(detalleTramite, currentTenantId);
  /**
   * Ruta al asistente de pasos. Vive aquí y no en cada llamador porque el `?t=` del SuperAdmin
   * (trámite de OTRA compañía) tiene que viajar igual desde la fila y desde el modal de detalle.
   */
  const abrirAsistente = useCallback(
    (id: string, tenantIdFila?: string) =>
      router.push(
        isAdmin && tenantIdFila
          ? `/tramites/${id}?t=${encodeURIComponent(tenantIdFila)}`
          : `/tramites/${id}`,
      ),
    [router, isAdmin],
  );
  /**
   * HU #12196 — atajo "Ver historial de la placa" desde la fila. El gate NO es un permiso nuevo ni
   * una lectura propia del JWT: es el MISMO catálogo de módulos navegables que pinta el dock y que
   * decide si `?m=historial-placa` se abre o rebota al dashboard. Si aquí se usara otro criterio,
   * la fila podría ofrecer un atajo que el gate de la SPA rechaza acto seguido.
   */
  const { ids: navigableModuleIds } = useNavigableModules();
  const puedeVerHistorialPlaca = navigableModuleIds.includes('historial-placa');
  /**
   * Abre el módulo dedicado con la placa precargada, en vez de repintar la tabla del historial
   * dentro del listado: el PO pidió que la información sea LA MISMA que la del módulo, y dos
   * superficies que muestran lo mismo se separan en cuanto una de las dos cambie.
   *
   * SIN tenant, deliberadamente, y aunque la fila sepa el suyo: el alcance del historial lo decide
   * el servidor por ROL —el SuperAdmin ve la placa en todas las compañías— así que acotarlo al
   * tenant de la fila le escondería justo los trámites de otras empresas, que es el caso que motiva
   * el módulo. (Distinto del detalle del trámite: ese sí es un registro concreto de una compañía
   * concreta y por eso `TramiteDetalleModal` sí recibe `tenantId`.)
   */
  const verHistorialPlaca = useCallback(
    (placa: string) => {
      const normalizada = placa.trim().toUpperCase();
      if (!normalizada) return;
      router.push(`/?m=historial-placa&placa=${encodeURIComponent(normalizada)}`);
    },
    [router],
  );
  /** Click en badge Estado → modal de línea de tiempo del trámite (todas las modalidades). */
  const [trackingTramite, setTrackingTramite] = useState<InstanceSummary | null>(null);
  /** Click en línea Firmas → modal de tracking de identidad de esa parte. */
  const [identidadTracking, setIdentidadTracking] = useState<{
    item: InstanceSummary;
    parte: BiometricParte;
    rotulo: string;
    actor?: ActorTracking | null;
  } | null>(null);

  // HU #12104 — exportación a Excel. `exportNotice` es el resultado (cuántas filas, cuántos
  // archivos): sin él, un export repartido en tres archivos parece un fallo con dos descargas de más.
  const [exporting, setExporting] = useState(false);
  const [exportNotice, setExportNotice] = useState<string | null>(null);
  const [exportError, setExportError] = useState<string | null>(null);

  // Paginación contra el SERVIDOR (1-based): `page` y `pageSize` viajan como `skip`/`take`.
  const [page, setPage] = useState(1);
  /** Total del universo filtrado, tal y como lo cuenta el servidor. */
  const [total, setTotal] = useState(0);

  /** Tamaño de página: el elegido en esta pantalla o el que el gestor dejó en la sesión. */
  const [pageSize, recordarPageSize] = useTamanoDePagina(CLAVE_TABLA);
  /** Popover de motivo OT / subsanación abierto (un solo id a la vez). */
  const [openPopoverId, setOpenPopoverId] = useState<string | null>(null);
  /**
   * HU #13380 — la pausa ICT en lote ya no tiene selección propia: sale de `lote` (una casilla por
   * fila). La selección se conserva al cambiar de página, así que se guarda el resumen de cada fila
   * al marcarla para poder decidir si es un borrador ICT aunque ya no esté en la página vigente.
   */
  const [resumenesMarcados, setResumenesMarcados] = useState<ReadonlyMap<string, InstanceSummary>>(
    () => new Map(),
  );

  // El respiro tras la última tecla. 350 ms es el rango en que una pausa se lee como «terminé de
  // escribir» sin que la tabla se sienta perezosa.
  useEffect(() => {
    // El setState va dentro del temporizador, no en el cuerpo del efecto: es diferido.
    const id = setTimeout(() => setBusquedaAplicada(search), 350);
    return () => clearTimeout(id);
  }, [search]);

  // HU #14481/#14480 (Epic #14471) — entrada con filtro desde la URL: las cifras de Inicio y el buscador Ctrl K llegan
  // con ?placa=, ?estado= o ?atajo=. Se siembra UNA vez al montar, con el mismo patrón que la bandeja del OT
  // (ClientProceduresSection, ?placa/?vin/?status): sin parámetros el listado arranca igual que siempre, y un valor
  // desconocido se ignora para no dejar el filtro en una opción que no existe. Se lee window.location para no exigir
  // un boundary de router ni tocar las pruebas que montan la tabla fuera de una app real.
  useEffect(() => {
    if (typeof window === 'undefined') return;
    const params = new URLSearchParams(window.location.search);
    const placa = params.get('placa')?.trim().toUpperCase().replace(/\s+/g, '');
    const estadoParam = params.get('estado')?.trim();
    const atajoParam = params.get('atajo')?.trim();
    /* eslint-disable react-hooks/set-state-in-effect -- siembra desde la URL al montar: no hay otro momento para leerla */
    if (placa) {
      setSearch(placa);
      setBusquedaAplicada(placa);
    }
    const atajoDef = atajoParam ? ATAJOS_GESTOR.find((a) => a.key === atajoParam) : undefined;
    if (atajoDef) {
      // Igual que elegirlo en la búsqueda rápida: el atajo trae su estado.
      setAtajo(atajoDef.key);
      setEstado(atajoDef.estado ?? '');
    } else if (
      estadoParam &&
      ((ESTADOS_TRAMITE as readonly string[]).includes(estadoParam) || estadoParam === FILTRO_RECHAZADO_PREASIGNACION)
    ) {
      setEstado(estadoParam as EstadoFiltro);
    }
    /* eslint-enable react-hooks/set-state-in-effect */
  }, []);

  // Épica #14775 (HU 2.4) — Deep-link desde el correo de notificación (?instanceId=&t=):
  // abre el detalle del trámite directamente cuando el SuperAdmin llega desde el correo del muro.
  useEffect(() => {
    if (typeof window === 'undefined') return;
    const params = new URLSearchParams(window.location.search);
    const instanceIdParam = params.get('instanceId')?.trim();
    const tenantParam = params.get('t')?.trim() || undefined;
    // Ola muro-gestor (A-23): `hilo` viaja tal cual; la tarjeta lo valida contra el enum (A-25).
    const hiloParam = params.get('hilo');
    if (!instanceIdParam) return;
    let cancelled = false;
    void tramitesClient
      .getInstance(instanceIdParam, tenantParam)
      .then((detail) => {
        if (cancelled || !detail) return;
        const fieldVal = (key: string): string | null =>
          detail.fieldValues?.find((f) => f.fieldKey === key)?.valueText ?? null;
        const summary: InstanceSummary = {
          id: detail.id,
          tenantId: detail.tenantId ?? tenantParam ?? '',
          companiaNombre: null,
          referenceNumber: detail.referenceNumber,
          estado: detail.status,
          rejectedFrom: detail.rejectedFrom ?? null,
          modalidad: 'OTROS',
          placa: fieldVal('plate'),
          vin: fieldVal('vin'),
          vehiculoMarca: fieldVal('vehicle_brand'),
          vehiculoLinea: fieldVal('vehicle_line'),
          compradorNombre: null,
          compradorDocumento: null,
          organismoTransito: detail.channelTransitOfficeName ?? null,
          pasoActual: 0,
          totalPasos: 0,
          createdAt: detail.createdAt,
          draftFinalizedAt: detail.draftFinalizedAt ?? null,
          identityValidationStatus: null,
          signaturePending: false,
          canSubmit: false,
          prioritario: Boolean(detail.prioritario),
        };
        setDetalleInitialHilo(hiloParam);
        setDetalleTramite(summary);
      })
      .catch(() => {
        // Si no existe o el usuario no tiene acceso, el listado permanece operativo.
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // HU #12107 — catálogo de campos filtrables. Degrada con elegancia: si no carga, la tabla se
  // pinta igual con su listado y la barra ofrece reintentar (AC7). Nunca bloquea el render.
  useEffect(() => {
    let active = true;
    void tramitesClient
      .listFilterFields()
      .then((fields) => {
        if (!active) return;
        setQueryFields(fields);
        setFieldsError(false);
      })
      .catch(() => {
        if (active) setFieldsError(true);
      });
    return () => {
      active = false;
    };
  }, [fieldsKey]);

  // Config compañía: qué modalidades no se pueden iniciar (No permitir trámites…).
  useEffect(() => {
    let active = true;
    void tramitesClient
      .getConsultationConfig()
      .then((cfg) => {
        if (!active) return;
        const block = cfg.blockProcedureFamily;
        setBlockNew({
          matricula: block?.matriculas ?? false,
          traspaso: block?.traspaso ?? false,
        });
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, []);

  /** Modal «Enviar al OT» (ADR-0059: asignado → entregado) desde la tabla. */
  const [processTarget, setProcessTarget] = useState<InstanceSummary | null>(null);
  useBloqueoScroll(Boolean(processTarget));
  const [soatPagado, setSoatPagado] = useState(false);
  const [impuestoPagado, setImpuestoPagado] = useState(false);
  const [processActing, setProcessActing] = useState(false);
  const [processError, setProcessError] = useState<string | null>(null);
  /**
   * Salvedad con la que el trámite avanzó (p. ej. sin SOAT vigente). No es un error: el modal se
   * queda abierto mostrándola para que el gestor sepa en qué condiciones lo envió al OT.
   */
  const [processWarning, setProcessWarning] = useState<string | null>(null);
  /** Bug #13194 (P3) — carga del PDF del SOAT desplegada (se abre sola ante 409 soat_no_vigente). */
  const [soatSoporteAbierto, setSoatSoporteAbierto] = useState(false);
  /** Carga del PDF del impuesto departamental desplegada (igual que la del SOAT). */
  const [impuestoSoporteAbierto, setImpuestoSoporteAbierto] = useState(false);
  /** HU #13266 (AC2) — si FLITO ya marcó el impuesto, el check va fijo («Pagado (comprobante cargado)»). */
  const impuestoFlito = useImpuestoPagadoPorFlito(
    processTarget?.id ?? null,
    isAdmin ? processTarget?.tenantId : undefined,
  );

  const openProcesar = (item: InstanceSummary) => {
    setProcessTarget(item);
    setSoatPagado(false);
    setImpuestoPagado(false);
    setProcessError(null);
    setProcessWarning(null);
    setSoatSoporteAbierto(false);
    setImpuestoSoporteAbierto(false);
  };

  const confirmProcesar = async () => {
    if (!processTarget) return;
    setProcessActing(true);
    setProcessError(null);
    setProcessWarning(null);
    try {
      const res = await tramitesClient.enviarAlOt(
        processTarget.id,
        // Con la marca de FLITO se manda `true`: es lo que el gestor ve marcado (y el backend no la desmarca).
        { soatPagado, impuestoDepartamentalPagado: impuestoFlito === 'flito' || impuestoPagado },
        isAdmin ? processTarget.tenantId : undefined,
      );
      // El trámite ya está en Entregado: la fila lo refleja al instante y acto seguido se recarga
      // la página con sus contadores, para que salga del filtro «Asignado» si está activo y la
      // tira de KPIs no se quede vieja (un «Entregado» dentro de «Asignado» confunde).
      setItems((prev) =>
        prev.map((it) => (it.id === processTarget.id ? { ...it, estado: 'entregado' } : it)),
      );
      void load();
      if (res?.warningMessage) {
        setProcessWarning(res.warningMessage);
      } else {
        setProcessTarget(null);
      }
    } catch (err) {
      // Bug #13194 (P4) — gate de firma: en asignado el asistente ya no es editable, así que el
      // mensaje no remite al paso 4: dice quién falta por firmar y qué sigue.
      if (esErrorFirmaPendiente(err)) {
        setProcessError(
          mensajeFirmaPendiente((err as { problem?: Record<string, unknown> | null }).problem, 'asignado'),
        );
        return;
      }
      // Bug #13194 (P3) — el RUNT no reporta el SOAT y la compañía no deja continuar: la salida es
      // cargar el PDF del SOAT aquí mismo y reintentar.
      const code = (err as { problem?: { title?: unknown } | null } | null)?.problem?.title;
      if (code === 'soat_no_vigente') setSoatSoporteAbierto(true);
      setProcessError(err instanceof Error ? err.message : 'No se pudo enviar el trámite al OT.');
    } finally {
      setProcessActing(false);
    }
  };

  /**
   * Los criterios que resuelve el SERVIDOR, tal y como están aplicados ahora mismo.
   *
   * Vive aparte de `load` porque tiene DOS consumidores: el listado y el recorrido del export
   * (HU #12104). Con una copia en cada sitio, el día que se añada un filtro habría que acordarse de
   * ponerlo también en el export — y hasta que alguien lo notara, el Excel traería filas que la
   * pantalla no está mostrando. Así el filtro nuevo llega al archivo sin tocar el export.
   *
   * NO incluye `skip`/`take`: la paginación es cosa de cada consumidor.
   */
  const buildListQuery = useCallback((): ListInstancesParams => {
    const query: ListInstancesParams = {};
    // Epic #12686 — el atajo suma sus condiciones a las del usuario sin entrar en «+ Filtro».
    const atajoActivo = atajoGestor(atajo);
    const condiciones = [...appliedCondiciones, ...(atajoActivo?.condiciones ?? [])];
    if (condiciones.length > 0) query.condiciones = condiciones;
    if (atajoActivo?.busquedaRapida) query.busquedaRapida = atajoActivo.busquedaRapida;
    // Estado y familia van al SERVIDOR, no al array ya traído: el listado devuelve como mucho
    // SERVER_LIST_TAKE filas, así que filtrarlos en cliente respondía "los borradores que cupieron
    // en la ventana" en vez de "los borradores del tenant". Con pocos trámites daba igual; con un
    // tenant grande la respuesta era incompleta y nada lo delataba.
    if (estado) query.estado = estado;
    if (modalidad) query.modalidad = modalidad;
    // HU #12187/#12188 — la búsqueda libre y el marcado prioritario también van al servidor. En el
    // cliente miraban solo las filas traídas: la búsqueda devolvía «sin resultados» para trámites
    // que sí existen, y el prioritario, con paginación real, habría pasado de mirar 200 filas a
    // mirar las diez de la página a la vista.
    if (busquedaAplicada.trim()) query.busqueda = busquedaAplicada.trim();
    if (soloPrioritarios) query.prioritario = true;
    if (appliedCreatedFrom.trim()) query.createdFrom = appliedCreatedFrom.trim();
    if (appliedCreatedTo.trim()) query.createdTo = appliedCreatedTo.trim();
    if (appliedUpdatedFrom.trim()) query.updatedFrom = appliedUpdatedFrom.trim();
    if (appliedUpdatedTo.trim()) query.updatedTo = appliedUpdatedTo.trim();
    if (sortBy) {
      query.sortBy = sortBy;
      query.sortDir = sortDir;
    }
    return query;
  }, [
    appliedCondiciones,
    atajo,
    appliedCreatedFrom,
    appliedCreatedTo,
    appliedUpdatedFrom,
    appliedUpdatedTo,
    busquedaAplicada,
    estado,
    modalidad,
    soloPrioritarios,
    sortBy,
    sortDir,
  ]);

  /**
   * HU #12363 — una página del listado según el ALCANCE. Con la red activa se usan las rutas
   * `network/**` (mismo cuerpo más `childTenantId`); con el alcance propio la llamada es idéntica a
   * la de siempre. Es un único punto de decisión para que la tabla y el export no puedan divergir.
   */
  const buscarPagina = useCallback(
    (query: ListInstancesParams) =>
      networkActive
        ? tramitesClient.searchNetworkInstances({ ...query, childTenantId })
        : tramitesClient.searchInstances(query),
    [networkActive, childTenantId],
  );
  /**
   * HU #13380 — selección para la descarga masiva. El filtro es el de `buildListQuery` sin el orden
   * (reordenar no cambia el universo); la página no entra, así que cambiar de página conserva la
   * selección (AC3) y cambiar un criterio la reinicia (AC4). `total` sale de la búsqueda del alcance
   * vigente (`searchInstances` o `searchNetworkInstances`): es el total real de la vista (V-d).
   *
   * HU #13419 — el alcance de red NO va en el filtro: entra en la clave de la selección (cambiarlo
   * la reinicia, AC3) y viaja en la RAÍZ del cuerpo (`alcanceRed`) en los dos modos (AC1/AC2).
   */
  const filtroLote = useMemo(() => {
    const criterios = buildListQuery();
    delete criterios.sortBy;
    delete criterios.sortDir;
    return criterios;
  }, [buildListQuery]);
  const alcanceLote = networkActive ? (childTenantId ?? 'red') : null;
  const lote = useSeleccionLote({ filtro: filtroLote, total, alcance: alcanceLote });
  /** HU #13419 AC6 — nombre de la hija del alcance vigente (de la lista del selector), si hay. */
  const nombreHijaLote = useMemo(
    () => (childTenantId ? (red.children.find((c) => c.id === childTenantId)?.nombre ?? null) : null),
    [childTenantId, red.children],
  );
  const etiquetaAlcanceLote = networkActive ? (nombreHijaLote ? `Red · ${nombreHijaLote}` : 'Red') : null;
  /**
   * HU #13419 AC5 — con la vista de red activa se pregunta `GET /network/documentos` (una vez por
   * activación, con `AbortSignal`) y «Descargar ZIP» solo se ofrece con `documentosRed=true`: ni
   * mientras se consulta, ni si está apagado, ni si la consulta falla o da 403 (fail-closed). Con
   * «Mi compañía» no se consulta y el botón sigue igual. Defensa: si aun así el servidor responde 403
   * `network_documents_disabled` al crear el lote, la vista de red deja de ofrecerlo en la página.
   */
  const documentosRed = useDocumentosRed(networkActive && puedeLote && !isAdmin);
  const [descargaRedApagada, setDescargaRedApagada] = useState(false);
  // Code review Obs3 — el 403 vale solo para la consulta en curso: al cambiar `networkActive` o al
  // volver `documentosRed` a «consultando» (nueva activación) se olvida, para que el botón reaparezca
  // si el Super Admin encendió el interruptor. Patrón «ajustar estado al cambiar una prop».
  const consultandoRed = documentosRed === 'consultando';
  const [redPrevia, setRedPrevia] = useState({ networkActive, consultandoRed });
  if (redPrevia.networkActive !== networkActive || redPrevia.consultandoRed !== consultandoRed) {
    setRedPrevia({ networkActive, consultandoRed });
    if (redPrevia.networkActive !== networkActive || consultandoRed) setDescargaRedApagada(false);
  }
  const descargaRedNoDisponible: string | null = !networkActive
    ? null
    : descargaRedApagada || documentosRed === 'apagado'
      ? 'La descarga en ZIP no está habilitada para la vista de red.'
      : documentosRed === 'no_disponible'
        ? 'No se pudo comprobar si la descarga en ZIP está habilitada para la vista de red.'
        : null;
  const alRechazoRed = useCallback((codigo: string) => {
    if (codigo === 'network_documents_disabled') setDescargaRedApagada(true);
  }, []);
  // HU #13382 — el seguimiento global (Shell) muestra el lote recién creado o el que ya corre (409).
  const { mostrarLote } = useMostrarLoteDescarga();
  const limpiarSeleccionLote = lote.limpiar;
  const alCrearLote = useCallback(
    (creado: LoteConsolidados) => {
      limpiarSeleccionLote();
      // HU #13419 AC6 — el aviso resuelve el nombre de la hija por `alcanceHijaId` (useNombreHijaLote).
      mostrarLote(creado);
    },
    [limpiarSeleccionLote, mostrarLote],
  );
  /**
   * HU #13387 (W-f) — el Super Admin crea el lote con las MISMAS cabeceras que el listado. El
   * listado sale sin `filterTenantId` (buildListQuery no lo pone; la red usa solo Bearer), así que
   * la creación tampoco lleva X-Tenant-Id: nunca el tenant activo ni el interno del JWT. La compañía
   * se acota con la condición `compania` del filtro. El Gestor sigue con la creación por defecto.
   */
  const crearLoteSuperAdmin = useCallback(
    (seleccion: ModeloSeleccionLote<unknown>, tipoDocumento?: TipoDocumentoLote) =>
      consolidadoLotesClient.crearLote({ seleccion, tipoDocumento, cabecerasDelListado: {} }),
    [],
  );
  const estadoTablaLote = loading ? 'cargando' : error ? 'error' : total === 0 ? 'vacio' : 'lleno';
  const contarEstados = useCallback(
    (query: ListInstancesParams) =>
      networkActive
        ? tramitesClient.searchNetworkEstadoCounts({ ...query, childTenantId })
        : tramitesClient.searchEstadoCounts(query),
    [networkActive, childTenantId],
  );

  // Totales por familia (pestañas). Va SIN el filtro de familia —cada pestaña cuenta la suya— y nunca falla: un 404 o un
  // error devuelven `null` y las pestañas se pintan sin números, sin mensaje en pantalla.
  const contarFamilias = useCallback(
    async (query: ListInstancesParams): Promise<TotalesFamilia | null> => {
      try {
        const { modalidad: _modalidad, ...sinFamilia } = query;
        return (
          (await (networkActive
            ? tramitesClient.searchNetworkFamiliaCounts({ ...sinFamilia, childTenantId })
            : tramitesClient.searchFamiliaCounts(sinFamilia))) ?? null
        );
      } catch {
        return null;
      }
    },
    [networkActive, childTenantId],
  );

  // «Acciones ▾»: las masivas que crean o modifican, con los mismos permisos y `data-testid` que tenían como botones sueltos.
  const accionesItems: ActionsMenuItem[] = [
    // HU #14910 — «Cambio masivo a entregado»: solo con el permiso del slug masivo (el SuperAdmin entra por bypass).
    ...(puedeCambioMasivo
      ? [
          {
            key: 'cambio-masivo-entregado',
            label: 'Cambio masivo a entregado',
            ariaLabel: 'Cambio masivo de trámites asignados a entregado',
            icon: ICONO_ARCHIVO_SUBIR,
            onSelect: () => router.push(ENVIO_OT_MASIVO_RUTA),
            testId: 'tramites-cambio-masivo-entregado',
          },
        ]
      : []),
    ...(onBulkUpload && puedeCrearAlguna
      ? [
          {
            key: 'carga-masiva',
            label: 'Carga masiva',
            ariaLabel: 'Cargar trámites de forma masiva desde un archivo Excel',
            icon: ICONO_ARCHIVO_SUBIR,
            onSelect: () => onBulkUpload(),
            disabled: blockNew.matricula && blockNew.traspaso,
            disabledReason: 'La compañía tiene bloqueada la creación de trámites.',
            testId: 'tramites-carga-masiva',
          },
        ]
      : []),
  ];

  // Cada carga se numera y solo la más reciente pinta: si los filtros cambian mientras una consulta sigue en
  // vuelo (p. ej. el estado sembrado desde la URL, HU #14481), la respuesta vieja no puede pisar a la nueva.
  const cargaVigenteRef = useRef(0);

  // Bug #15315 — `conservarFilas`: refresca sin pasar por «cargando», que desmonta las filas y con ellas la
  // ventana de la acción que se acaba de ejecutar (el usuario no alcanzaba a leer sus avisos).
  const load = useCallback(async ({ conservarFilas = false }: { conservarFilas?: boolean } = {}) => {
    // HU #12363 — la cabeza espera a conocer su alcance guardado: si no, pediría primero «lo propio»
    // y acto seguido «la red», y la primera respuesta se pintaría para desaparecer al instante.
    if (!alcanceListo) return;
    const carga = ++cargaVigenteRef.current;
    if (!conservarFilas) setLoading(true);
    setError(null);
    try {
      // HU #12188 — se pide LA PÁGINA, no una ventana fija. Antes iba `take: 200, skip: 0` y la
      // tabla paginaba en memoria: con más de 200 trámites, las páginas siguientes sencillamente
      // no existían.
      const query = { ...buildListQuery(), take: pageSize, skip: (page - 1) * pageSize };
      // Las dos llamadas van en paralelo: la tabla y la tira de KPIs son independientes y
      // encadenarlas solo sumaría latencia. Los conteos no pueden salir de `data` — esa es la
      // PÁGINA, y la tira habla del universo entero.
      const [page1, counts, familias] = await Promise.all([
        buscarPagina(query),
        contarEstados(query),
        contarFamilias(query),
      ]);
      if (carga !== cargaVigenteRef.current) return;
      setItems(page1.items);
      setTotal(page1.total);
      setEstadoCounts(counts);
      setFamiliaTotales(familias);
      setHayCambios(false);
      // HU #12726 (C.4) — si el detalle está abierto, sincronizar la fila con el listado recién pedido.
      setDetalleTramite((prev) => {
        if (!prev) return null;
        return page1.items.find((i) => i.id === prev.id) ?? prev;
      });

      // Red de seguridad: si el universo encogió por debajo de la página en la que estaba el gestor
      // —al volver del asistente, o porque otro usuario cerró trámites— la respuesta llega vacía y
      // la tabla diría «sin resultados» estando llena. Los once puntos que cambian un criterio ya
      // vuelven a la página 1; esto cubre lo que cambia SIN que nadie toque un filtro.
      const ultimaPagina = Math.max(1, Math.ceil(page1.total / pageSize));
      if (page > ultimaPagina) setPage(ultimaPagina);
    } catch (err) {
      if (carga !== cargaVigenteRef.current) return;
      // La acción sí se hizo: si solo falló el refresco, la tabla se queda y se ofrece actualizarla.
      if (conservarFilas) setHayCambios(true);
      else setError(err instanceof Error ? err.message : 'Error desconocido');
    } finally {
      if (carga === cargaVigenteRef.current) setLoading(false);
    }
  }, [alcanceListo, buildListQuery, buscarPagina, contarEstados, contarFamilias, page, pageSize]);

  // Epic #12686 (HU #12808) — la tira se mantiene al día sola; la tabla, no. Si la tarjeta elegida
  // cambió de cifra, se avisa en vez de mover las filas bajo el cursor.
  useSondeoDeConteos({
    activo: alcanceListo,
    pedir: () => {
      const query = buildListQuery();
      return Promise.all([contarEstados(query), contarFamilias(query)]);
    },
    alRecibir: ([conteos, familias]) => {
      setEstadoCounts(conteos);
      setFamiliaTotales(familias);
      if (estado && (conteos[estado] ?? 0) !== total) setHayCambios(true);
    },
  });

  useEffect(() => {
    // Carga/refresca al montar y al cambiar refreshKey: los setState de `load`
    // ocurren tras el await (no es setState síncrono).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load, refreshKey]);

  /**
   * Conteo por estado para la tira KPI. Viene del servidor (`/instances/estado-counts`), NO de
   * `items`: `items` es una página de como mucho SERVER_LIST_TAKE filas, así que contarla decía
   * "69 borradores" cuando el tenant tenía muchos más.
   *
   * El backend aplica el resto de filtros y descarta el de estado, que es lo que hace que las siete
   * tarjetas sigan diciendo a dónde puede moverse el gestor después de elegir una.
   */
  const estadoCountsMostrados = useMemo(() => {
    // Se construye desde el catálogo: un estado nuevo (ADR-0059 añadió tres) entra aquí solo. El
    // pseudo-estado «rechazado desde preasignación» lo cuenta el servidor aparte (subconjunto de
    // rechazado) y se pinta como una tarjeta más.
    const c = {} as Record<EstadoFiltro, number>;
    for (const key of ESTADOS_TRAMITE) c[key] = estadoCounts[key] ?? 0;
    c[FILTRO_RECHAZADO_PREASIGNACION] = estadoCounts[FILTRO_RECHAZADO_PREASIGNACION] ?? 0;
    return c;
  }, [estadoCounts]);

  // HU #12188 — YA NO QUEDA NINGÚN FILTRO EN EL CLIENTE.
  //
  // Los tres que sobrevivían aquí se fueron al servidor por la misma razón, en tres tandas: la
  // compañía (filtro del catálogo), el estado y la familia, y ahora la búsqueda libre y el
  // marcado prioritario. Un filtro aplicado sobre las filas ya traídas no responde «los borradores
  // del tenant» sino «los borradores que cupieron», que es una respuesta distinta y silenciosamente
  // incompleta — y con paginación real habría empeorado: la ventana pasa de 200 filas a las diez de
  // la página a la vista.
  //
  // La consecuencia para la exportación es que ya no tiene nada que reaplicar: lo que el servidor
  // devuelve ES lo que la pantalla muestra.

  /**
   * HU #12104 — descarga a Excel de TODO lo que cumple los filtros, no de la página a la vista.
   *
   * <p>Exportar solo las diez filas de pantalla sería una trampa: el archivo parecería completo y
   * nadie lo comprobaría. Y exportar lo que la tabla tiene en memoria no serviría tampoco — el
   * listado trae como mucho {@link SERVER_LIST_TAKE} filas, así que el archivo diría «los borradores
   * que cupieron en la ventana» en vez de «los borradores del tenant».</p>
   *
   * <p>Por eso recorre el servidor de {@link SERVER_LIST_TAKE} en {@link SERVER_LIST_TAKE} —el tope
   * DURO del endpoint, pedir más no trae más— hasta agotar el total, y reparte en archivos de
   * {@link EXPORT_BATCH_SIZE} filas en vez de truncar. Cada archivo se dispara apenas se arma,
   * dentro de la misma interacción del clic, para no depender de que el usuario pida «el resto».</p>
   *
   * <p>Se manda SIEMPRE `take`/`skip` aunque no haya ningún filtro: sin parámetros el endpoint cae
   * en su ruta histórica, que devuelve el top-N sin paginar y sin `total` — el recorrido no tendría
   * dónde parar.</p>
   */
  const handleExportExcel = useCallback(async () => {
    setExporting(true);
    setExportNotice(null);
    setExportError(null);
    try {
      const base = buildListQuery();
      const campos = tramitesExportFields(effectiveColumns);
      const columnasExcel: DataColumn<InstanceSummary>[] = campos.map((campo) => ({
        id: campo.id,
        label: campo.label,
        group: 'Trámites',
        value: campo.value,
        raw: campo.raw,
        width: campo.width,
      }));
      const idsVisibles = campos.map((c) => c.id);
      const sello = selloDeArchivo(new Date());

      // La primera página se pide aparte porque de ella sale el `total` con el que se sabe cuántas
      // quedan. Se guarda para reusarla como página 1 del recorrido en vez de volver a pedirla.
      const primeraPagina = await buscarPagina({
        ...base,
        skip: 0,
        take: SERVER_LIST_TAKE,
      });

      // Desde la HU #12188 no queda ningún filtro en el cliente: el `total` del servidor ES el
      // universo exportado, y no hay nada que reaplicar página a página. El aviso sigue contando
      // filas REALES —es lo honesto— pero ya no puede diferir del total por filtros escondidos.
      const { exportadas, archivos } = await exportarPorLotes<InstanceSummary>({
        total: primeraPagina.total,
        pageSize: SERVER_LIST_TAKE,
        traerPagina: async (pagina, pageSize) => {
          const filas =
            pagina === 1
              ? primeraPagina.items
              : (
                  await buscarPagina({
                    ...base,
                    skip: (pagina - 1) * pageSize,
                    take: pageSize,
                  })
                ).items;
          return filas;
        },
        volcar: (lote, parte) => {
          download(
            buildWorkbook('Trámites', columnasExcel, lote, idsVisibles),
            nombreArchivoTramites(sello, parte),
            XLSX_MIME,
          );
        },
      });

      if (exportadas === 0) {
        setExportNotice('Ningún trámite cumple los filtros activos: no se descargó ningún archivo.');
        return;
      }
      setExportNotice(
        archivos > 1
          ? `Se exportaron ${exportadas} trámites en ${archivos} archivos de hasta ${EXPORT_BATCH_SIZE} filas cada uno, con ${idsVisibles.length} columnas.`
          : `Se exportaron ${exportadas} trámites con ${idsVisibles.length} columnas.`,
      );
    } catch (err) {
      setExportError(
        err instanceof Error ? `No se pudo exportar: ${err.message}` : 'No se pudo exportar.',
      );
    } finally {
      setExporting(false);
    }
  }, [buildListQuery, buscarPagina, effectiveColumns]);


  // HU #10536 — sin orden explicito por columna, el backend devuelve los prioritarios primero. Al
  // marcar uno desde la tabla se replica ESE mismo criterio en cliente, para que suba a la primera
  // fila en el acto en vez de quedarse en su sitio hasta el siguiente refetch o hasta recargar la
  // pagina. `sort` es estable, asi que dentro de cada grupo se conserva el orden que vino del
  // backend. Con un orden explicito por cabecera (`sortBy`) NO se reordena: ahi manda lo que pidio
  // el usuario, y colar los prioritarios arriba contradiria la columna que acaba de elegir.
  const ordenados = useMemo(() => {
    if (sortBy) return items;
    return [...items].sort(
      (a, b) => Number(b.prioritario ?? false) - Number(a.prioritario ?? false),
    );
  }, [items, sortBy]);

  // El total lo cuenta el SERVIDOR sobre el universo filtrado: es lo que hace que la cuenta de la
  // paginación y las tarjetas de estado digan lo mismo que la tabla puede alcanzar.
  const totalPages = Math.max(1, Math.ceil(total / pageSize));
  const safePage = Math.min(page, totalPages);
  // Lo que se pinta es la página que trajo el servidor, tal cual: ya viene acotada y del tamaño
  // pedido. Recortarla aquí otra vez solo podría esconder filas que el servidor sí contó.
  const paginated = ordenados;

  // Al cambiar cualquier filtro se vuelve a la primera página: la combinación
  // de criterios redefine el conjunto, así que arrancar desde el inicio es lo
  // esperado. Se hace en los handlers (no en un effect) para no reaccionar a
  // cambios derivados.
  const handleSearchChange = (v: string) => {
    setSearch(v);
    setPage(1);
  };
  const handleModalidadChange = (v: '' | ProcedureFamily) => {
    setModalidad(v);
    // Epic #12686 — si la tarjeta elegida no existe en la nueva pestaña (p. ej. Asignado en
    // Traspaso), el filtro de estado se quita: dejarlo aplicado filtraría por una tarjeta que ya no
    // se ve y la tabla quedaría vacía sin explicación.
    if (estado && !panelesDeEstado(perspectivaPaneles, v).includes(estado)) setEstado('');
    setPage(1);
  };
  const handleEstadoChange = (v: '' | EstadoFiltro) => {
    setEstado(v);
    // Epic #12686 — tarjeta y atajo no se acumulan: elegir una tarjeta suelta el atajo.
    setAtajo('');
    setPage(1);
  };
  /**
   * Epic #12686 (HU #12806) — elegir un atajo suelta la tarjeta anterior; si el atajo es de un solo
   * estado (p. ej. «Más de 5 días» es Entregado), ese estado queda en la tira y su tarjeta se resalta.
   */
  const handleAtajoChange = (key: '' | AtajoGestor) => {
    setAtajo(key);
    setEstado(atajoGestor(key)?.estado ?? '');
    setPage(1);
  };
  const handlePrioritariosChange = (v: boolean) => {
    setSoloPrioritarios(v);
    setPage(1);
  };

  /**
   * HU #12188 — cambiar el tamaño de página vuelve al principio: con otro tamaño, «la página 5» no
   * describe el mismo tramo, así que quedarse en ella llevaría a un sitio que el gestor no eligió.
   */
  const handlePageSizeChange = (v: number) => {
    recordarPageSize(v);
    setPage(1);
  };

  // HU #10536 — marca/desmarca la prioridad con actualización optimista; revierte si el backend falla.
  // No cambia el estado del ciclo de vida, solo el flag de ordenamiento. La fila SUBE en el acto:
  // `ordenados` reordena en cliente con el mismo criterio del backend, asi que no hay que esperar
  // al siguiente refetch ni recargar la pagina para ver el efecto de haber marcado la prioridad.
  const handleTogglePriority = useCallback(
    async (id: string, next: boolean, tenantId: string) => {
      // HU #12362 — red de seguridad: una fila de la red no monta el control, pero si llegara por
      // un atajo, ni se toca el estado local ni se llama al servidor.
      if (isNetworkReadOnly({ tenantId }, currentTenantId)) return;
      setItems((prev) =>
        prev.map((it) => (it.id === id ? { ...it, prioritario: next } : it)),
      );
      try {
        await tramitesClient.setPriority(id, next, isAdmin ? tenantId : undefined);
      } catch {
        setItems((prev) =>
          prev.map((it) => (it.id === id ? { ...it, prioritario: !next } : it)),
        );
      }
    },
    [isAdmin, currentTenantId],
  );

  // HU #11055 — visor del consolidado. El disparo va en un effect porque el hook toma el instanceId
  // del render, y en el clic el trámite elegido todavía no está en estado.
  // HU #12786 (AC1/AC3) — el id del resumen solo dice que HAY consolidado (gobierna si la acción se
  // ofrece); el PDF se pide a la ruta de entrega, que lo reconstruye solo si está desactualizado.
  // Una petición de entrega por clic: el effect depende del trámite elegido, no del resultado.
  const consolidadoPreview = useAttachmentPreview(
    consolidadoTramite?.id ?? null,
    isAdmin ? consolidadoTramite?.tenantId : undefined,
    { nombreRespaldo: { radicado: consolidadoTramite?.referenceNumber, placa: consolidadoTramite?.placa } },
  );
  const abrirConsolidado = consolidadoPreview.openConsolidado;
  useEffect(() => {
    if (!consolidadoTramite?.consolidadoAttachmentId) return;
    void abrirConsolidado();
  }, [consolidadoTramite, abrirConsolidado]);

  // ICT (paridad v1) — pausar/reanudar un trámite ICT con actualización optimista; revierte si falla.
  // HU #14668 (AC1): observation editable al pausar Y al reanudar (null = keep en backend; "" limpia).
  const handleTogglePause = useCallback(
    async (id: string, next: boolean, tenantId: string, observation: string | null) => {
      if (isNetworkReadOnly({ tenantId }, currentTenantId)) return; // HU #12362
      setItems((prev) =>
        prev.map((it) =>
          it.id === id
            ? { ...it, isPaused: next, pausedObservation: observation }
            : it,
        ),
      );
      try {
        await tramitesClient.pauseInstance(id, next, observation, isAdmin ? tenantId : undefined);
      } catch (err) {
        setItems((prev) =>
          prev.map((it) => (it.id === id ? { ...it, isPaused: !next } : it)),
        );
        throw err; // propagar al modal para mostrar estado de error (HU #14668)
      }
    },
    [isAdmin, currentTenantId],
  );

  /**
   * HU #13380 — alterna una fila en la selección única y recuerda su resumen (ver
   * `resumenesMarcados`). Lo usan las casillas de las filas en vez de `lote.alternar`.
   */
  const { alternar: alternarLote, limpiar: limpiarLote } = lote;

  // Épica #14676 (HU 5.7) — «Volver al listado» del resultado de la carga de documentos: limpia la selección y refresca.
  const { volverAlListado } = useSenalesCargaDocumentos();
  const volverAlListadoVisto = useRef(volverAlListado);
  useEffect(() => {
    if (volverAlListado === volverAlListadoVisto.current) return;
    volverAlListadoVisto.current = volverAlListado;
    limpiarLote();
    void load();
  }, [volverAlListado, limpiarLote, load]);
  const alternarFilaSeleccion = useCallback(
    (id: string): boolean => {
      const fila = items.find((it) => it.id === id);
      if (fila) setResumenesMarcados((prev) => new Map(prev).set(id, fila));
      return alternarLote(id);
    },
    [items, alternarLote],
  );
  const seleccionFilas = useMemo(
    () => ({ estaSeleccionado: lote.estaSeleccionado, alternar: alternarFilaSeleccion }),
    [lote.estaSeleccionado, alternarFilaSeleccion],
  );

  /**
   * HU #12362 (AC6) + HU #13380 — de la selección única, cuáles se pausan (borradores ICT PROPIOS)
   * y cuántos quedan fuera: los de la red (solo consulta) y los que no son borradores ICT. La fila
   * vigente manda sobre el resumen guardado (lleva el `isPaused` optimista).
   */
  const pausaEnModo = pausaLoteDisponibleEnModo(lote.modo);
  const particionPausa = useMemo(() => {
    const porId = new Map(items.map((it) => [it.id, it] as const));
    return partirSeleccionParaPausa(
      pausaEnModo ? lote.modelo.ids : [],
      (id) => porId.get(id) ?? resumenesMarcados.get(id),
      currentTenantId,
    );
  }, [items, pausaEnModo, lote.modelo.ids, resumenesMarcados, currentTenantId]);

  /**
   * Bug #13109 (punto 3) — como el menú por fila, la barra ofrece una sola acción según el estado
   * de los propios seleccionados: todos pausados → Reanudar; ninguno → Pausar; mezcla → ninguna.
   */
  const accionPausa = accionPausaLote(particionPausa.pausables);
  const muestraPausa = seleccionTieneBorradorIct(particionPausa);

  // Épica #14676 (HU 5.1) — trámites marcados uno a uno para «Cargar documentos». Como la pausa, solo
  // aplica con ids conocidos en el cliente (no con «todos los del filtro»); el resumen guardado al marcar
  // cubre las filas de otras páginas. Un id sin resumen no se puede verificar: estado vacío = no elegible.
  const marcadosParaCarga = useMemo<TramiteMarcado[]>(() => {
    if (lote.modo !== 'ids') return [];
    const porId = new Map(items.map((it) => [it.id, it] as const));
    return lote.modelo.ids.map((id) => {
      const fila = porId.get(id) ?? resumenesMarcados.get(id);
      return {
        id,
        referenceNumber: fila?.referenceNumber ?? id,
        placa: fila?.placa ?? null,
        estado: fila?.estado ?? '',
        tenantId: fila?.tenantId ?? null,
        companiaNombre: fila?.companiaNombre ?? null,
        tipoNombre: fila?.tipoNombre ?? null,
      };
    });
  }, [items, lote.modo, lote.modelo.ids, resumenesMarcados]);

  // HU #14668 (AC2) — estado del modal de pausa masiva.
  const [bulkPauseModalState, setBulkPauseModalState] = useState<{ paused: boolean } | null>(null);

  /**
   * HU #14668 (AC2) — pausa/reanuda en lote. `mode` controla las observaciones (también al reanudar):
   * - 'keep': no cambia observaciones (observationMode keep).
   * - 'single': misma observation para todos.
   * - 'perItem': observation por id vía items[].
   */
  const handleBulkPause = useCallback(
    async (
      paused: boolean,
      mode: 'keep' | 'single' | 'perItem' = 'keep',
      globalObs: string | null = null,
      perItemObs: Map<string, string | null> = new Map(),
    ) => {
      // HU #12362 — solo los propios: ni actualización optimista ni llamada para los de la red.
      const pausables = particionPausa.pausables;
      if (pausables.length === 0) {
        limpiarLote();
        return;
      }
      const pausablesIds = new Set(pausables.map((it) => it.id));
      // Optimista sobre las filas seleccionadas (solo tienen sentido las ICT en borrador).
      setItems((prev) =>
        prev.map((it) => {
          if (!pausablesIds.has(it.id) || it.origin !== 'ict' || it.estado !== 'borrador') return it;
          let newObs: string | null = it.pausedObservation ?? null;
          if (mode === 'single') newObs = globalObs;
          else if (mode === 'perItem') newObs = perItemObs.get(it.id) ?? it.pausedObservation ?? null;
          // keep: conserva newObs actual
          return { ...it, isPaused: paused, pausedObservation: newObs };
        }),
      );
      // El superadmin puede seleccionar trámites de varias compañías; el endpoint masivo se acota por
      // X-Tenant-Id, así que se agrupa por tenant y se llama una vez por compañía.
      const byTenant = new Map<string, typeof pausables>();
      for (const it of pausables) {
        const arr = byTenant.get(it.tenantId) ?? [];
        arr.push(it);
        byTenant.set(it.tenantId, arr);
      }
      try {
        await Promise.all(
          Array.from(byTenant.entries()).map(([tenantId, items]) =>
            tramitesClient.pauseInstancesMassive(
              {
                ids: items.map((i) => i.id),
                paused,
                observationMode: mode,
                observation: mode === 'single' ? globalObs : null,
                items:
                  mode === 'perItem'
                    ? items.map((i) => ({
                        id: i.id,
                        observation: perItemObs.get(i.id) ?? null,
                      }))
                    : undefined,
              },
              isAdmin ? tenantId : undefined,
            ),
          ),
        );
      } catch (err) {
        void load(); // ante fallo parcial, refresca para reflejar el estado real del backend
        throw err; // propagar al modal para mostrar estado de error
      } finally {
        limpiarLote();
      }
    },
    [particionPausa, isAdmin, load, limpiarLote],
  );

  const hasServerFilters =
    appliedCondiciones.length > 0 ||
    appliedCreatedFrom.trim() !== '' ||
    appliedCreatedTo.trim() !== '' ||
    appliedUpdatedFrom.trim() !== '' ||
    appliedUpdatedTo.trim() !== '';

  const hasActiveFilters =
    search.trim() !== '' ||
    modalidad !== '' ||
    estado !== '' ||
    atajo !== '' ||
    soloPrioritarios ||
    hasServerFilters ||
    sortBy !== '';

  /**
   * Lo que el usuario ya tocó en la tarjeta de filtros pero TODAVÍA no aplicó: filtros específicos
   * añadidos, un periodo elegido o fechas propias escritas. "Empezar de cero" tiene que poder
   * borrarlo también — si solo mirara lo aplicado, quedaban chips a la vista con el botón apagado.
   */
  const hasDraftFilters =
    draftCondiciones.length > 0 ||
    periodo !== 'Sin periodo' ||
    rangoPropioDesde !== '' ||
    rangoPropioHasta !== '';

  const applyServerFilters = () => {
    setAppliedCondiciones(draftCondiciones);

    // "Periodo" → fechas: "Rango propio" usa lo que el usuario escribió en el popover; cualquier
    // otro periodo predefinido se calcula con rangoDePeriodo. "Sin periodo" no filtra (null).
    const rango =
      periodo === 'Rango propio'
        ? rangoPropioDesde || rangoPropioHasta
          ? { desde: rangoPropioDesde, hasta: rangoPropioHasta }
          : null
        : rangoDePeriodo(periodo, new Date());
    if (rangoSobre === 'created') {
      setAppliedCreatedFrom(rango?.desde ?? '');
      setAppliedCreatedTo(rango?.hasta ?? '');
      setAppliedUpdatedFrom('');
      setAppliedUpdatedTo('');
    } else {
      setAppliedUpdatedFrom(rango?.desde ?? '');
      setAppliedUpdatedTo(rango?.hasta ?? '');
      setAppliedCreatedFrom('');
      setAppliedCreatedTo('');
    }
    setPage(1);
  };

  const handleSortChange = (nextSortBy: string, nextSortDir: 'asc' | 'desc') => {
    setSortBy(nextSortBy);
    setSortDir(nextSortDir);
    setPage(1);
  };

  /**
   * Quitar un chip retira la condición del borrador Y de lo aplicado, y recarga.
   *
   * <p>El chip habla de lo que está filtrando AHORA: quitarlo solo del borrador dejaría la tabla
   * igual y el chip desaparecido, que se lee como que el filtro no hacía nada.</p>
   */
  const handleQuitarCondicion = (fieldId: string) => {
    setDraftCondiciones((prev) => prev.filter((c) => c.fieldId !== fieldId));
    setAppliedCondiciones((prev) => prev.filter((c) => c.fieldId !== fieldId));
    setPage(1);
  };

  const clearFilters = () => {
    setSearch('');
    setModalidad('');
    setEstado('');
    setAtajo('');
    setSoloPrioritarios(false);
    setDraftCondiciones([]);
    setRangoSobre('created');
    setPeriodo('Sin periodo');
    setRangoPropioDesde('');
    setRangoPropioHasta('');
    setAppliedCondiciones([]);
    setAppliedCreatedFrom('');
    setAppliedCreatedTo('');
    setAppliedUpdatedFrom('');
    setAppliedUpdatedTo('');
    setSortBy('');
    setSortDir('desc');
    setPage(1);
  };

  // Quita el chip de periodo: limpia borrador (periodo + rango propio) Y lo ya aplicado al
  // backend (createdFrom/To o updatedFrom/To, según a qué apuntaba) — mismo criterio que
  // `handleToggleFiltroEspecifico` para los filtros específicos.
  const handleQuitarPeriodo = () => {
    setPeriodo('Sin periodo');
    setRangoPropioDesde('');
    setRangoPropioHasta('');
    setAppliedCreatedFrom('');
    setAppliedCreatedTo('');
    setAppliedUpdatedFrom('');
    setAppliedUpdatedTo('');
    setPage(1);
  };

  /** Mockup chrome: Actualizar limpia búsqueda y filtro de estado, luego recarga. */
  const handleRefresh = () => {
    setSearch('');
    setEstado('');
    setAtajo('');
    setPage(1);
    void load();
  };

  // Épica #14416 — un solo «Nuevo trámite» según el ancho: cabecera fuera de celular, debajo de los contadores en celular.
  const esMovil = useEsMovil();

  return (
    // Sin tarjeta blanca envolvente: en el diseño la pantalla es una pila de bloques sobre el
    // fondo azul claro (título en tarjeta, KPIs en tarjeta, tabs desnudos, filas como tarjetas).
    // Meter todo dentro de un contenedor blanco aplanaba esa jerarquía.
    <section className="flex min-w-0 flex-col gap-4">
      <ModuleTitle
        title="Gestión Integral de trámites"
        subtitle="Administra, monitorea y radica tus trámites ante organismos de tránsito en tiempo real."
        action={
          puedeCrearAlguna && !esMovil ? (
            <button
              type="button"
              onClick={() => onNewTramite?.()}
              disabled={blockNew.matricula && blockNew.traspaso}
              title={
                blockNew.matricula && blockNew.traspaso
                  ? 'La compañía tiene bloqueada la creación de trámites.'
                  : undefined
              }
              // HU #14482: `.btn` principal en la zona de acciones de la cabecera, como el page-header de la
              // propuesta (antes, a la derecha de la tira de estados). Rótulo en una línea.
              className={buttonClass({
                variant: 'primary',
                size: 'md',
                className: 'shrink-0',
              })}
            >
              <span>Nuevo trámite</span>
            </button>
          ) : undefined
        }
      />

      <div className="flex min-w-0 flex-col gap-4">
        {/* flit-tramites-chrome: tabs + filtros ANTES de KPIs */}
        <TramitesListToolbar
          modalidad={modalidad}
          familias={familyAccess.readable}
          onModalidadChange={handleModalidadChange}
          totales={familiaTotales}
          onRefresh={handleRefresh}
          loading={loading}
          hasActiveFilters={hasActiveFilters}
          soloPrioritarios={soloPrioritarios}
          onPrioritariosChange={handlePrioritariosChange}
          accionesItems={accionesItems}
          exportAction={
            <button
              type="button"
              onClick={() => void handleExportExcel()}
              disabled={exporting || loading}
              aria-label="Exportar el listado de trámites a Excel"
              title={COPY.A13}
              className={controlClaroCls(false)}
              data-testid="tramites-export-xlsx"
            >
              <Icono nombre="nube-bajar" className={`h-3.5 w-3.5 ${exporting ? 'animate-pulse' : ''}`} />
              {exporting ? 'Exportando…' : COPY.A13}
            </button>
          }
          actions={
            <>
              {/* HU #12363 — solo existe para una cabeza de grupo (AC1). Va delante de la búsqueda:
                  el alcance acota TODO lo demás. Al cambiarlo se vuelve a la página 1, como con
                  cualquier otro criterio; el resto de filtros se conserva. */}
              {red.isGroupParent ? (
                <NetworkScopeSelector
                  scope={red.scope}
                  onChange={(next) => {
                    red.setScope(next);
                    setPage(1);
                  }}
                  hijos={red.children}
                  childrenStatus={red.childrenStatus}
                  disabled={red.saving}
                />
              ) : null}
            <TramitesFiltrosBar
              claro
              rangoSobre={rangoSobre}
              onRangoSobreChange={setRangoSobre}
              periodo={periodo}
              onPeriodoChange={setPeriodo}
              rangoPropioDesde={rangoPropioDesde}
              rangoPropioHasta={rangoPropioHasta}
              onRangoPropioDesdeChange={setRangoPropioDesde}
              onRangoPropioHastaChange={setRangoPropioHasta}
              condicionesCount={appliedCondiciones.length}
              queryFields={queryFields}
              draftCondiciones={draftCondiciones}
              onDraftCondicionesChange={setDraftCondiciones}
              filtrosTestIdPrefix="tramites"
              fieldsError={
                fieldsError ? (
                  // Un catálogo que no carga NO deja la pantalla inservible: la tabla ya se pintó
                  // con su listado y aquí solo se dice qué falta y cómo reintentarlo.
                  <div className="px-1 py-2 text-xs text-muted-foreground">
                    <p>No se pudieron cargar los filtros.</p>
                    <button
                      type="button"
                      onClick={() => setFieldsKey((k) => k + 1)}
                      className="mt-1 font-semibold text-flit-brand hover:underline"
                      data-testid="tramites-filtros-reintentar"
                    >
                      Reintentar
                    </button>
                  </div>
                ) : undefined
              }
              search={search}
              onSearchChange={handleSearchChange}
              onAplicar={applyServerFilters}
              onEmpezarDeCero={clearFilters}
              empezarDeCeroDisabled={!hasActiveFilters && !hasDraftFilters}
              columnSelector={
                <ColumnSelector
                  // HU #12363 — sin «Cliente»: esa la enciende el alcance de red, no el usuario.
                  columns={selectableColumnsFor(digitoPlacaEnAlcance)}
                  visible={applyTodosYMatriculasColumns(visibleColumns, digitoPlacaEnAlcance)}
                  onChange={(next) => {
                    // HU #14744 — fuera de «Todos» y «Matrículas» la columna no se ofrece, pero la preferencia
                    // guardada la conserva: así reaparece al volver a la pestaña.
                    const guardadas =
                      digitoPlacaEnAlcance
                        ? []
                        : visibleColumns.filter((k) => TRAMITES_TODOS_Y_MATRICULAS_KEYS.includes(k));
                    setVisibleColumns(
                      TRAMITES_COLUMN_KEYS.filter((k) => next.includes(k) || guardadas.includes(k)),
                    );
                  }}
                  order={columnOrder}
                  onReorder={setColumnOrder}
                  onReset={resetColumns}
                  label="Columnas"
                  disabled={savingColumns}
                  buttonClassName={controlClaroCls(columnasPersonalizadas)}
                />
              }
              // HU #12578 (Feature #12565, AC2) — el botón "Revocatorias" que abría la vista dedicada
              // se retira del toolbar: el filtro "Revocado" del EstadoFunnel ya cubre ese caso de uso
              // directo en el listado principal, sin una pantalla aparte (pedido del usuario
              // 2026-09-16). La ruta /tramites/revocatorias no se borra aquí — queda fuera de alcance.
            />
            </>
          }
        />

        {/* HU #12104 — resultado de la exportación. El reparto en varios archivos necesita decirse:
            tres descargas seguidas sin explicación se leen como un fallo, no como un archivo por
            lote. `role="status"` para que un lector de pantalla lo anuncie sin robar el foco. */}
        {exportError ? (
          <InlineAlert tone="warning" title="No se pudo exportar">
            {exportError}
          </InlineAlert>
        ) : null}
        {exportNotice ? (
          <p
            role="status"
            className="text-xs text-muted-foreground"
            data-testid="tramites-export-aviso"
          >
            {exportNotice}
          </p>
        ) : null}

        {/* KPIs por estado (filtro). HU #14482: «Nuevo trámite» pasó a la cabecera; la tira ocupa todo el ancho. */}
        <div className="flex items-stretch gap-4">
          {!loading && !error ? (
            <div className="min-w-0 flex-1">
              <EstadoFunnel
                counts={estadoCountsMostrados}
                estados={panelesVisibles}
                selected={estado}
                onSelect={handleEstadoChange}
              />
            </div>
          ) : null}
        </div>

        {/* Épica #14416 — celular: «Nuevo trámite» pasa debajo de los contadores, a lo ancho. Fuera de celular
            va en la cabecera (ModuleTitle). Misma acción y mismo bloqueo. */}
        {puedeCrearAlguna && esMovil ? (
          <div>
            <button
              type="button"
              onClick={() => onNewTramite?.()}
              disabled={blockNew.matricula && blockNew.traspaso}
              title={
                blockNew.matricula && blockNew.traspaso
                  ? 'La compañía tiene bloqueada la creación de trámites.'
                  : undefined
              }
              className={buttonClass({ variant: 'primary', size: 'md', className: 'w-full justify-center' })}
            >
              <span>Nuevo trámite</span>
            </button>
          </div>
        ) : null}

        {hayCambios && !loading ? <AvisoHayCambios onActualizar={() => void load()} /> : null}

        {/* Epic #12686 (HU #12806) — atajos sin conteo. No se desmonta mientras carga y sigue visible
            si la carga falla: un atajo que el servidor rechaza (p. ej. demasiados borradores) tiene
            que poder quitarse. */}
        {alcanceListo ? (
          <BusquedaRapidaAcordeon
            items={ATAJOS_GESTOR}
            selected={atajo}
            onSelect={(key) => handleAtajoChange(key as '' | AtajoGestor)}
            storageKey="tramites.busqueda-rapida"
          />
        ) : null}

        {/* Tira de chips: SOLO existe si hay periodo o alguna condición aplicada */}
        <TramitesFiltrosChips
          periodo={periodo}
          onQuitarPeriodo={handleQuitarPeriodo}
          condiciones={appliedCondiciones}
          fields={queryFields}
          onQuitarCondicion={handleQuitarCondicion}
          onLimpiarTodo={clearFilters}
        />

        {/* HU #13380 — UNA barra para la selección única: «Descargar ZIP» con el permiso de descarga
            masiva y «Pausar»/«Reanudar» si la selección lleva borradores ICT propios. Con el permiso
            la barra está siempre (AC7 de #13380); sin él solo aparece al marcar un borrador ICT, y no
            ofrece «Seleccionar todos» ni nada de la descarga. */}
        {puedeLote || puedeCargarDocs || lote.contador > 0 ? (
          <BarraSeleccionLote
            estadoTabla={estadoTablaLote}
            estadoCabecera={lote.estadoCabecera}
            contador={lote.contador}
            todosDelFiltro={lote.modo === 'filtro'}
            onAlternarTodos={lote.alternarTodos}
            onLimpiar={lote.limpiar}
            mensajeTope={lote.mensajeTope}
            etiquetaRegion="Acciones sobre los trámites seleccionados"
            permiteSeleccionarTodos={puedeLote}
          >
            {/* HU #13381 — «Descargar ZIP»: crear el lote limpia la selección (AC2). HU #13382 — el
                lote creado y el del 409 `lote_activo` pasan al seguimiento global del Shell. HU #13387 —
                el Super Admin elige el tipo y crea con las cabeceras del listado. */}
            {/* HU #13419 AC5 — en la vista de red, mientras `documentosRed` no responde, no hay botón. */}
            {!puedeLote ||
            (networkActive && documentosRed === 'consultando' && !descargaRedNoDisponible) ? null : (
              <BotonDescargaMasivaZip
                seleccion={lote.modelo}
                contador={lote.contador}
                onCreado={alCrearLote}
                onLoteActivo={mostrarLote}
                selectorTipo={isAdmin}
                crear={isAdmin ? crearLoteSuperAdmin : undefined}
                alcanceRed={isAdmin ? undefined : lote.alcance}
                etiquetaAlcance={etiquetaAlcanceLote}
                onRechazoRed={alRechazoRed}
                noDisponible={descargaRedNoDisponible}
              />
            )}
            {/* Épica #14676 (HU 5.1) — «Cargar documentos»: nueva y aparte del Excel y de la descarga. */}
            {puedeCargarDocs && lote.modo === 'ids' ? (
              <BotonCargarDocumentos marcados={marcadosParaCarga} esSuperAdmin={isAdmin} />
            ) : null}
            {puedeCargarDocs && lote.modo === 'filtro' ? (
              <span className="text-muted-foreground">
                «Cargar documentos» aplica a trámites marcados uno a uno
              </span>
            ) : null}
            {/* ICT (paridad v1 pause-unpause-massive) + HU #12362 (AC6): las acciones solo existen si
                hay borradores ICT PROPIOS; los demás se cuentan aparte, con su motivo, para que la
                exclusión no sea muda. */}
            {muestraPausa && accionPausa === 'pausar' ? (
              <button
                type="button"
                onClick={() => setBulkPauseModalState({ paused: true })}
                className="inline-flex items-center gap-1 rounded-lg border border-[var(--border-strong)] px-2.5 py-1 font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand "
              >
                <Icono nombre="pausa" className="h-3.5 w-3.5" /> Pausar
              </button>
            ) : null}
            {muestraPausa && accionPausa === 'reanudar' ? (
              <button
                type="button"
                onClick={() => setBulkPauseModalState({ paused: false })}
                className="inline-flex items-center gap-1 rounded-lg border border-flit-brand/40 px-2.5 py-1 font-semibold text-flit-brand transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
              >
                <Icono nombre="avance" className="h-3.5 w-3.5" /> Reanudar
              </button>
            ) : null}
            {muestraPausa && particionPausa.excluidosRed > 0 ? (
              <span className="inline-flex items-center gap-1 text-muted-foreground">
                <Icono nombre="ojo" className="h-3.5 w-3.5" />
                {textoExcluidosRed(particionPausa.excluidosRed)}
              </span>
            ) : null}
            {muestraPausa && particionPausa.excluidosNoIct > 0 ? (
              <span className="text-muted-foreground">
                {textoExcluidosNoIct(particionPausa.excluidosNoIct)}
              </span>
            ) : null}
            {!pausaEnModo ? (
              <span className="text-muted-foreground">{NOTA_PAUSA_MODO_FILTRO}</span>
            ) : null}
          </BarraSeleccionLote>
        ) : null}

        <TableBody
          loading={loading}
          error={error}
          paginated={paginated}
          total={total}
          pageSize={pageSize}
          onPageSizeChange={handlePageSizeChange}
          visibleColumns={effectiveColumns}
          gridLayout={gridLayout}
          columnWidths={columnWidths}
          page={safePage}
          totalPages={totalPages}
          onPageChange={setPage}
          hasActiveFilters={hasActiveFilters}
          sortBy={sortBy}
          sortDir={sortDir}
          onSortChange={handleSortChange}
          openPopoverId={openPopoverId}
          onTogglePopover={(id) => setOpenPopoverId((prev) => (prev === id ? null : id))}
          onClosePopover={() => setOpenPopoverId(null)}
          onRetry={() => void load()}
          onClearFilters={clearFilters}
          onTogglePriority={handleTogglePriority}
          onTogglePause={handleTogglePause}
          seleccionLote={seleccionFilas}
          puedeLote={puedeLote || puedeCargarDocs}
          onProcesar={openProcesar}
          onOpen={abrirAsistente}
          onVerDocumentos={setDocsTramite}
          onVerConsolidado={setConsolidadoTramite}
          onOpenDetalle={abrirDetalle}
          onOpenTrackingTramite={setTrackingTramite}
          onOpenIdentidadTracking={setIdentidadTracking}
          puedeVerHistorialPlaca={puedeVerHistorialPlaca}
          onVerHistorialPlaca={verHistorialPlaca}
          isAdmin={isAdmin}
          onAdminActionSuccess={() => void load({ conservarFilas: true })}
          currentTenantId={currentTenantId}
        />
      </div>

      {/* HU #11054 — panel de documentos del expediente sobre el propio listado. */}
      <TramiteDocumentosModal
        open={docsTramite !== null}
        onClose={() => setDocsTramite(null)}
        instanceId={docsTramite?.id ?? null}
        referenceNumber={docsTramite?.referenceNumber ?? ''}
        tenantId={isAdmin ? docsTramite?.tenantId : undefined}
        placa={docsTramite?.placa ?? null}
      />

      {/* HU #11055 — visor del consolidado, abierto directo desde la fila. */}
      <AttachmentPreview
        preview={{
          ...consolidadoPreview,
          close: () => {
            consolidadoPreview.close();
            setConsolidadoTramite(null);
          },
        }}
      />

      {/* Frente C, etapa 1 — modal de detalle para trámites ya radicados (estado ≠ 'borrador'). */}
      <TramiteDetalleModal
        open={detalleTramite !== null}
        onClose={() => {
          setDetalleTramite(null);
          setDetalleInitialPanel(null);
          setDetalleInitialHilo(null);
        }}
        instanceId={detalleTramite?.id ?? null}
        tenantId={isAdmin ? detalleTramite?.tenantId : undefined}
        item={detalleTramite}
        initialPanel={detalleInitialPanel}
        initialHilo={detalleInitialHilo}
        // HU #12362 — trámite de un cliente hijo: solo lectura y sin gestión de documentos.
        readOnly={detalleConsulta}
        consultaMode={detalleConsulta}
        // Subsanar desde el detalle: el modal enciende el flag y delega el salto al asistente aquí,
        // que es donde vive la ruta con el `?t=` del SuperAdmin.
        onAbrirAsistente={(it) => {
          setDetalleTramite(null);
          abrirAsistente(it.id, it.tenantId);
        }}
      />

      {/* HU #12185 — la fila entera, no solo su id: la ficha del panel se arma con campos que ya
          viajan en el listado, así que abrirlo no cuesta ninguna consulta más que el historial. */}
      <TramiteTrackingModal
        open={trackingTramite !== null}
        onClose={() => setTrackingTramite(null)}
        item={trackingTramite}
        tenantId={isAdmin ? trackingTramite?.tenantId : undefined}
      />

      <IdentidadParteTrackingModal
        open={identidadTracking !== null}
        onClose={() => setIdentidadTracking(null)}
        instanceId={identidadTracking?.item.id ?? null}
        tenantId={isAdmin ? identidadTracking?.item.tenantId : undefined}
        parte={identidadTracking?.parte ?? 'comprador'}
        rotulo={identidadTracking?.rotulo ?? 'Comprador'}
        actor={identidadTracking?.actor ?? null}
      />

      {processTarget && (
        <div
          // Homologación #14507: velo, panel y franja del Modal, en su sitio (mismo foco y cierre).
          className={`fixed inset-0 z-[90] flex items-center justify-center px-4 ${DIALOGO_VELO}`}
          role="dialog"
          aria-modal="true"
          aria-labelledby="procesar-plate-title"
        >
          <div
            className={`${DIALOGO_PANEL} flex max-h-[90dvh] w-full max-w-md flex-col`}
            onClick={(e) => e.stopPropagation()}
          >
            <div className={DIALOGO_FRANJA}>
              <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
              <h2 id="procesar-plate-title" className={DIALOGO_FRANJA_TITULO}>
                Enviar al organismo de tránsito
              </h2>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto overscroll-contain p-6">
            <p className="text-sm opacity-80">
              {processTarget.referenceNumber}
              {processTarget.placa ? ` · ${processTarget.placa}` : ''}
            </p>
            <p className="mt-2 text-xs opacity-70">
              El OT ya asignó la placa. Marca los checks opcionales si aplican y envía el trámite
              al organismo para que pueda aprobar o rechazar.
            </p>
            <div className="mt-4 space-y-2">
              <label className="flex cursor-pointer items-center gap-2 text-sm">
                <input
                  type="checkbox"
                  className="h-4 w-4 max-lg:h-6 max-lg:w-6 accent-flit-brand"
                  checked={soatPagado}
                  onChange={(e) => setSoatPagado(e.target.checked)}
                  disabled={processActing || !!processWarning}
                />
                SOAT pagado
              </label>
              <ImpuestoDepartamentalCheck
                estado={impuestoFlito}
                checked={impuestoPagado}
                onChange={setImpuestoPagado}
                disabled={processActing || !!processWarning}
              />
            </div>
            <SoatSoporteAsignado
              instanceId={processTarget.id}
              tenantId={isAdmin ? processTarget.tenantId : undefined}
              abierto={soatSoporteAbierto}
              onToggle={setSoatSoporteAbierto}
              disabled={processActing || !!processWarning}
              onResultado={(r) => {
                // El soporte ya acredita el SOAT: el error anterior deja de ser cierto.
                if (r.estado === 'vigente') setProcessError(null);
              }}
            />
            <ImpuestoSoporteAsignado
              instanceId={processTarget.id}
              tenantId={isAdmin ? processTarget.tenantId : undefined}
              abierto={impuestoSoporteAbierto}
              onToggle={setImpuestoSoporteAbierto}
              // Con el comprobante de FLITO cargado no se reemplaza (HU #13265): la sección no se ofrece activa.
              disabled={processActing || !!processWarning || impuestoFlito === 'flito'}
              onResultado={(r) => {
                // Con el soporte cargado el gestor ya acredita el pago: el check sale marcado (lo puede desmarcar).
                if (r.estado === 'registrado') setImpuestoPagado(true);
              }}
            />
            {processError ? (
              <InlineAlert tone="warning" title="No se pudo enviar el trámite" className="mt-4">
                {processError}
              </InlineAlert>
            ) : null}
            {processWarning ? (
              <InlineAlert tone="warning" title="Trámite enviado al OT con advertencia" className="mt-4">
                {processWarning}
              </InlineAlert>
            ) : null}
            <div className="mt-5 flex gap-3">
              {processWarning ? (
                <button
                  type="button"
                  className={buttonClass({ className: 'flex-1' })}
                  onClick={() => setProcessTarget(null)}
                >
                  Entendido
                </button>
              ) : (
                <>
                  <button
                    type="button"
                    className={buttonClass({ variant: 'secondary', className: 'flex-1' })}
                    onClick={() => setProcessTarget(null)}
                    disabled={processActing}
                  >
                    Cancelar
                  </button>
                  <button
                    type="button"
                    className={buttonClass({ className: 'flex-1' })}
                    disabled={processActing}
                    onClick={() => void confirmProcesar()}
                  >
                    {processActing ? 'Enviando…' : 'Enviar al OT'}
                  </button>
                </>
              )}
            </div>
            </div>
          </div>
        </div>
      )}


      {/* HU #14668 (AC2) — modal de pausa/reanuda masiva con observación por modo. */}
      {bulkPauseModalState !== null ? (
        <PausaMasivaModal
          open
          paused={bulkPauseModalState.paused}
          pausables={particionPausa.pausables}
          onClose={() => setBulkPauseModalState(null)}
          onConfirm={handleBulkPause}
        />
      ) : null}
    </section>
  );
}

// ── HU #14668 (AC2) — Modal de pausa/reanuda masiva con observación ──────────────────────────────

type BulkObsMode = 'keep' | 'single' | 'perItem';

function PausaMasivaModal({
  open,
  paused,
  pausables,
  onClose,
  onConfirm,
}: {
  open: boolean;
  paused: boolean;
  pausables: InstanceSummary[];
  onClose: () => void;
  onConfirm: (
    paused: boolean,
    mode: BulkObsMode,
    globalObs: string | null,
    perItemObs: Map<string, string | null>,
  ) => Promise<void>;
}) {
  const [mode, setMode] = useState<BulkObsMode>('keep');
  const [globalObs, setGlobalObs] = useState('');
  const [perItemObs, setPerItemObs] = useState<Map<string, string>>(() => {
    const m = new Map<string, string>();
    for (const it of pausables) m.set(it.id, it.pausedObservation ?? '');
    return m;
  });
  const [busy, setBusy] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  // Estado inicial al montar: el padre desmonta el modal al cerrar (`bulkPauseModalState === null`),
  // así que no hace falta resetear con useEffect (evita react-hooks/set-state-in-effect).

  const handleConfirm = async () => {
    setBusy(true);
    setErrorMsg(null);
    try {
      const perItemMap = new Map<string, string | null>();
      for (const [id, val] of perItemObs) perItemMap.set(id, val.trim() || null);
      await onConfirm(paused, mode, globalObs.trim() || null, perItemMap);
      onClose();
    } catch {
      setErrorMsg('Ocurrió un error al procesar la pausa. Verifica la conexión e intenta de nuevo.');
    } finally {
      setBusy(false);
    }
  };

  const title = paused ? 'Pausar trámites' : 'Reanudar trámites';
  const count = pausables.length;

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={title}
      icono={paused ? 'pausa' : 'avance'}
      iconBg={paused ? 'var(--color-flit-primary)' : 'var(--color-flit-brand)'}
      description={`${count} trámite${count !== 1 ? 's' : ''} seleccionado${count !== 1 ? 's' : ''}`}
      size="lg"
      busy={busy}
      footer={
        <div className="flex justify-end gap-2">
          <button
            type="button"
            onClick={onClose}
            disabled={busy}
            className="rounded-full border border-border px-4 py-1.5 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={() => void handleConfirm()}
            disabled={busy}
            className="rounded-full px-4 py-1.5 text-xs font-semibold text-white transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
            style={{ background: 'linear-gradient(135deg,var(--color-flit-brand),var(--color-flit-tech))' }}
          >
            {busy ? 'Procesando…' : 'Confirmar'}
          </button>
        </div>
      }
    >
      {/* Estado de error */}
      {errorMsg ? (
        <InlineAlert tone="warning" title="Error al procesar" className="mb-4">
          {errorMsg}
        </InlineAlert>
      ) : null}

      {/* HU #14668: mismos modos de observación al pausar y al reanudar. */}
      <div className="mb-4">
        <fieldset>
          <legend className="mb-2 text-sm font-semibold text-foreground">
            Observaciones
          </legend>
          <div className="flex flex-col gap-2">
            {(
              [
                ['keep', 'Dejar observaciones tal cual'],
                ['single', 'Una observación para todos'],
                ['perItem', 'Editar por trámite'],
              ] as const
            ).map(([val, label]) => (
              <label key={val} className="flex cursor-pointer items-center gap-2 text-sm">
                <input
                  type="radio"
                  name="bulk-obs-mode"
                  value={val}
                  checked={mode === val}
                  onChange={() => setMode(val)}
                  className="accent-flit-brand"
                  disabled={busy}
                />
                {label}
              </label>
            ))}
          </div>
        </fieldset>

        {mode === 'single' && (
          <div className="mt-3">
            <label htmlFor="bulk-global-obs" className="mb-1 block text-xs font-medium text-muted-foreground">
              Observación para todos
            </label>
            <textarea
              id="bulk-global-obs"
              rows={3}
              maxLength={250}
              value={globalObs}
              onChange={(e) => setGlobalObs(e.target.value)}
              disabled={busy}
              placeholder="Escribe la observación (opcional, máx. 250 caracteres)"
              className="w-full resize-none rounded-lg border border-border bg-background px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
            />
            <p className="mt-0.5 text-right text-[11px] text-muted-foreground">{globalObs.length}/250</p>
          </div>
        )}
      </div>

      {/* Lista de trámites pausables */}
      <div
        className="max-h-64 overflow-y-auto rounded-lg border border-border"
        role="list"
        aria-label="Trámites a procesar"
      >
        {pausables.map((it, idx) => (
          <div
            key={it.id}
            role="listitem"
            className={`flex flex-col gap-1 px-3 py-2 ${idx < pausables.length - 1 ? 'border-b border-border' : ''}`}
          >
            <div className="flex items-center justify-between gap-2">
              <span className="text-xs font-semibold text-foreground">{it.placa ?? '—'}</span>
              <span className="text-xs text-muted-foreground">{it.referenceNumber}</span>
            </div>
            {mode === 'perItem' && (
              <div>
                <label
                  htmlFor={`obs-item-${it.id}`}
                  className="sr-only"
                >
                  Observación para {it.referenceNumber}
                </label>
                <textarea
                  id={`obs-item-${it.id}`}
                  rows={2}
                  maxLength={250}
                  value={perItemObs.get(it.id) ?? ''}
                  onChange={(e) =>
                    setPerItemObs((prev) => new Map(prev).set(it.id, e.target.value))
                  }
                  disabled={busy}
                  placeholder="Observación (opcional)"
                  className="w-full resize-none rounded-lg border border-border bg-background px-2 py-1.5 text-xs text-foreground placeholder:text-muted-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
                />
              </div>
            )}
            {mode === 'keep' && it.pausedObservation ? (
              <p className="text-xs text-muted-foreground italic">{it.pausedObservation}</p>
            ) : null}
            {mode === 'single' && globalObs.trim() ? (
              <p className="text-xs text-muted-foreground italic">{globalObs.trim()}</p>
            ) : null}
          </div>
        ))}
      </div>
    </Modal>
  );
}

/**
 * Cabecera ordenable (HU #12108).
 *
 * <p>Tres columnas del listado son COMPUESTAS: «Radicado» apila las dos fechas, «Vehículo» la placa
 * y el VIN, y «Trámite» el tipo y el estado. Un clic en la cabecera no puede expresar por cuál de
 * ellos se ordena, así que la cabecera abre un desplegable con sus datos y los dos sentidos.</p>
 *
 * <p>TODAS las columnas ordenables usan el mismo desplegable, también las de un solo dato. La
 * alternativa —clic que alterna cuando hay uno, menú cuando hay varios— hacía que dos cabeceras
 * vecinas idénticas respondieran distinto al mismo gesto, sin nada que lo anunciara.</p>
 *
 * <p>Cada dato es UNA fila con su nombre y un par de botones de sentido, en vez de N×2 filas
 * planas: con seis entradas seguidas que solo se diferencian por una flecha no se ve cuántos datos
 * hay realmente. El sentido se rotula según el tipo —una fecha ascendente es «Más antigua», no
 * «A-Z»—, porque si no hay que adivinar qué hace la flecha.</p>
 *
 * <p>Lo que se ofrece sale de `tramitesSortOptions`, la misma lista de subcampos que usa el Excel.
 * Si el gestor enciende la columna de desglose de un dato, éste deja de ofrecerse desde la celda
 * compuesta: si no, habría dos cabeceras distintas ordenando por lo mismo.</p>
 */
const SENTIDO_ETIQUETA: Record<'texto' | 'fecha' | 'numero', { asc: string; desc: string }> = {
  texto: { asc: 'A-Z', desc: 'Z-A' },
  fecha: { asc: 'Más antigua', desc: 'Más reciente' },
  // HU #12154 / HU #12371 — el radicado (FT1-0000012) se ordena por su consecutivo, no por el
  // texto: «A-Z» diría que todos los FT1 van antes que los FT2, y no es así. «Menor a mayor» es
  // lo que de verdad hace el servidor.
  numero: { asc: 'Menor a mayor', desc: 'Mayor a menor' },
};

function SortableHeaderCell({
  column,
  visibleColumns,
  sortBy,
  sortDir,
  onSortChange,
}: {
  column: TramitesColumnDef;
  visibleColumns: readonly string[];
  sortBy: string;
  sortDir: 'asc' | 'desc';
  onSortChange: (sortBy: string, sortDir: 'asc' | 'desc') => void;
}) {
  const opciones = tramitesSortOptions(column.key, visibleColumns);
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const panelRef = useRef<HTMLDivElement>(null);

  // Cierra al pulsar fuera o con Escape, y devuelve el foco al disparador: sin esto, quien navega
  // con teclado se queda dentro de un menú cerrado.
  useEffect(() => {
    if (!open) return undefined;
    const onDocDown = (e: MouseEvent) => {
      const target = e.target as Node;
      if (!panelRef.current?.contains(target) && !triggerRef.current?.contains(target)) {
        setOpen(false);
      }
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setOpen(false);
        triggerRef.current?.focus();
      }
    };
    document.addEventListener('mousedown', onDocDown);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDocDown);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  if (opciones.length === 0) {
    return <>{column.label}</>;
  }

  const activa = opciones.find((o) => o.sort === sortBy);
  const Icon = !activa ? ArrowUpDown : sortDir === 'asc' ? ICONO_ARRIBA : ICONO_ABAJO;

  return (
    <div className="relative inline-block">
      <button
        ref={triggerRef}
        type="button"
        onClick={() => setOpen((v) => !v)}
        aria-haspopup="menu"
        aria-expanded={open}
        // El nombre accesible dice por qué está ordenando AHORA, no solo que se puede ordenar: es
        // la única forma de saberlo sin ver el icono.
        aria-label={
          activa
            ? `Ordenar ${column.label}. Ahora: ${activa.label} ${sortDir === 'asc' ? 'ascendente' : 'descendente'}`
            : `Ordenar ${column.label}`
        }
        className={`inline-flex items-center gap-1.5 rounded-md px-1.5 py-0.5 normal-case text-inherit transition-colors hover:bg-white/10 ${
          activa ? 'text-[color:var(--di-highlight-decor)]' : ''
        }`}
      >
        {column.label}
        <Icon className={`h-3 w-3 ${activa ? 'opacity-100' : 'opacity-45'}`} aria-hidden="true" />
      </button>

      {open ? (
        <div
          ref={panelRef}
          role="menu"
          aria-label={`Ordenar por, en ${column.label}`}
          className="absolute left-0 top-full z-50 mt-1.5 w-[18rem] overflow-hidden rounded-xl border border-border bg-card normal-case shadow-[var(--kit-sombra)]"
        >
          <p className="border-b border-border px-3 py-2 text-[11px] font-semibold uppercase tracking-wide text-muted-foreground">
            Ordenar por
          </p>
          <div className="p-1.5">
            {opciones.map((opcion) => (
              <div
                key={opcion.id}
                className="rounded-lg px-2 py-1.5 [&+&]:mt-0.5 [&+&]:border-t [&+&]:border-border [&+&]:pt-2"
              >
                <p className="mb-1.5 text-xs font-medium text-foreground">
                  {opcion.label}
                </p>
                <span className="flex items-center gap-1.5">
                  {(['asc', 'desc'] as const).map((dir) => {
                    const seleccionada = sortBy === opcion.sort && sortDir === dir;
                    const Flecha = dir === 'asc' ? ICONO_ARRIBA : ICONO_ABAJO;
                    return (
                      <button
                        key={dir}
                        type="button"
                        role="menuitemradio"
                        aria-checked={seleccionada}
                        aria-label={`${opcion.label}: ${SENTIDO_ETIQUETA[opcion.kind][dir]}`}
                        onClick={() => {
                          onSortChange(opcion.sort, dir);
                          setOpen(false);
                        }}
                        className={`inline-flex flex-1 items-center justify-center gap-1 rounded-md border px-2 py-1 text-[11px] font-medium transition-colors ${
                          seleccionada
                            ? 'border-flit-brand bg-flit-brand text-white'
                            : 'border-border text-muted-foreground hover:bg-secondary'
                        }`}
                      >
                        <Flecha className="h-3 w-3" aria-hidden="true" />
                        {SENTIDO_ETIQUETA[opcion.kind][dir]}
                      </button>
                    );
                  })}
                </span>
              </div>
            ))}
          </div>
        </div>
      ) : null}
    </div>
  );
}

/**
 * HU #13380 — nombre accesible de la casilla única. Con el permiso de descarga es neutro (la
 * selección sirve a varias acciones); sin él la casilla solo existe en borradores ICT y sirve a la
 * pausa, así que lo dice, sin mencionar la descarga.
 */
export function etiquetaCasillaFila(
  radicado: string,
  { puedeLote, soloConsultaIct }: { puedeLote: boolean; soloConsultaIct: boolean },
): string {
  const base = `Seleccionar el trámite ${radicado}`;
  if (soloConsultaIct) return `${base} (solo consulta: queda excluido de la pausa en lote)`;
  return puedeLote ? base : `${base} para pausar/reanudar en lote`;
}

/** HU #13380 — lo que las filas necesitan de la selección única. */
interface SeleccionLoteFilas {
  estaSeleccionado: (id: string) => boolean;
  alternar: (id: string) => boolean;
}

/** Cuerpo de la tabla: maneja los 4 estados (cargando/error/vacío/datos). */
function TableBody({
  loading,
  error,
  paginated,
  total,
  pageSize,
  onPageSizeChange,
  visibleColumns,
  gridLayout,
  columnWidths,
  page,
  totalPages,
  onPageChange,
  hasActiveFilters,
  sortBy,
  sortDir,
  onSortChange,
  openPopoverId,
  onTogglePopover,
  onClosePopover,
  onRetry,
  onClearFilters,
  onTogglePriority,
  onTogglePause,
  seleccionLote,
  puedeLote,
  onProcesar,
  onOpen,
  onVerDocumentos,
  onVerConsolidado,
  onOpenDetalle,
  onOpenTrackingTramite,
  onOpenIdentidadTracking,
  puedeVerHistorialPlaca,
  onVerHistorialPlaca,
  isAdmin,
  onAdminActionSuccess,
  currentTenantId,
}: {
  loading: boolean;
  error: string | null;
  paginated: InstanceSummary[];
  /** Total del universo filtrado, contado por el SERVIDOR (no `paginated.length`). */
  total: number;
  pageSize: number;
  onPageSizeChange: (pageSize: number) => void;
  /** Selector de columnas: claves visibles, en el mismo orden que TRAMITES_COLUMNS. */
  visibleColumns: readonly string[];
  /** `gridTemplateColumns` + ancho mínimo, calculados UNA vez a partir de `visibleColumns` — la
   *  cabecera y cada fila lo reciben ya resuelto, así quedan alineados por construcción. */
  gridLayout: TramitesGridLayout;
  /** HU #14741 — anchos por columna ajustables arrastrando el borde de la cabecera. */
  columnWidths: ColumnWidthsState;
  page: number;
  totalPages: number;
  onPageChange: (page: number) => void;
  hasActiveFilters: boolean;
  sortBy: string;
  sortDir: 'asc' | 'desc';
  onSortChange: (sortBy: string, sortDir: 'asc' | 'desc') => void;
  openPopoverId: string | null;
  onTogglePopover: (id: string) => void;
  onClosePopover: () => void;
  onRetry: () => void;
  onClearFilters: () => void;
  onTogglePriority: (id: string, next: boolean, tenantId: string) => void;
  /** HU #14668 (AC1) — incluye observation para el modal de Pausar/Reanudar. */
  onTogglePause: (id: string, next: boolean, tenantId: string, observation: string | null) => void;
  /** HU #13380 — selección única de la tabla (descarga masiva y pausa ICT en lote). */
  seleccionLote: SeleccionLoteFilas;
  /** HU #13380 — permiso de descarga masiva: con él todas las filas llevan casilla (AC6). */
  puedeLote: boolean;
  onProcesar: (item: InstanceSummary) => void;
  onOpen: (id: string, tenantId: string) => void;
  onVerDocumentos: (item: InstanceSummary) => void;
  onVerConsolidado: (item: InstanceSummary) => void;
  /** Frente C, etapa 1 — abre el modal de detalle (trámites YA RADICADOS, estado ≠ 'borrador'). */
  onOpenDetalle: (item: InstanceSummary, opts?: OpenDetalleOptions) => void;
  /** Click en badge Estado → modal de línea de tiempo del trámite. */
  onOpenTrackingTramite: (item: InstanceSummary) => void;
  onOpenIdentidadTracking: (target: {
    item: InstanceSummary;
    parte: BiometricParte;
    rotulo: string;
    /** ADR-0053 — copropietario concreto; sin él, el tracking es de toda la parte. */
    actor?: ActorTracking | null;
  }) => void;
  /** HU #12196 — el usuario tiene acceso al módulo de historial por placa (gate RBAC del dock). */
  puedeVerHistorialPlaca: boolean;
  /** HU #12196 — abre el historial de esa placa. Recibe la placa, no la fila: el historial NO se
   *  acota al trámite ni a su compañía. */
  onVerHistorialPlaca: (placa: string) => void;
  /** HU #12163 — SuperAdmin viendo trámites de otra compañía (X-Tenant-Id de la fila en las
   *  acciones administrativas avanzadas). */
  isAdmin: boolean;
  /** HU #12163 — refresca la tabla tras una acción administrativa avanzada exitosa. */
  onAdminActionSuccess: () => void;
  /** HU #12362 — tenant del usuario (null para SuperAdmin); decide el modo consulta por fila. */
  currentTenantId: string | null;
}) {
  if (loading) {
    // Carga de la pantalla principal del módulo: va con el loader de marca y no con barras de
    // esqueleto. Las barras siguen siendo el patrón correcto DENTRO del detalle —allí cada bloque
    // carga por separado y el esqueleto conserva la silueta de la sección—, pero aquí se está
    // esperando la pantalla entera, y esa espera es la que el loader del módulo tiene que nombrar.
    return <CarLoaderModal label="Cargando trámites…" />;
  }

  if (error) {
    return (
      <div
        className="flex flex-col items-center justify-center gap-3 py-10 text-center"
        role="alert"
      >
        <p className="text-sm font-bold">Error al cargar trámites</p>
        <p className="text-xs opacity-60 max-w-xs">{error}</p>
        <button
          onClick={onRetry}
          className="px-5 py-2.5 rounded-xl text-xs font-semibold border"
          style={{ borderColor: 'var(--color-flit-brand)', color: 'var(--color-flit-brand)' }}
          aria-label="Reintentar cargar trámites"
        >
          Reintentar
        </button>
      </div>
    );
  }

  // HU #12188 — los dos vacíos se distinguen por si hay criterios activos, NO por el largo de la
  // página. Antes `items` era la ventana entera sin filtrar, así que un resultado vacío llegaba con
  // filas en memoria y bastaba mirarlas; ahora `items` ES la página, y una página vacía con un
  // filtro puesto se leía como «aún no hay trámites» — que suena a cuenta recién creada y no a un
  // filtro demasiado estrecho.
  if (total === 0 && !hasActiveFilters) {
    return (
      <div className="flex flex-col items-center justify-center gap-2 py-10 text-center">
        <p className="text-sm font-bold">Aún no hay trámites</p>
        <p className="text-xs opacity-60 max-w-xs">
          Inicia un trámite con el selector de modalidad de arriba para verlo
          aquí.
        </p>
      </div>
    );
  }

  // Vacío con filtros: hay trámites, pero ninguno coincide.
  if (total === 0) {
    return (
      <div className="flex flex-col items-center justify-center gap-3 py-10 text-center">
        <p className="text-sm font-bold">Sin resultados</p>
        <p className="text-xs opacity-60 max-w-xs">
          Ningún trámite coincide con la búsqueda o los filtros aplicados.
        </p>
        {hasActiveFilters && (
          <button
            onClick={onClearFilters}
            className="px-5 py-2.5 rounded-xl text-xs font-semibold border"
            style={{ borderColor: 'var(--color-flit-brand)', color: 'var(--color-flit-brand)' }}
            aria-label="Limpiar filtros"
          >
            Limpiar filtros
          </button>
        )}
      </div>
    );
  }

  // Columnas visibles, RE-ORDENADAS al orden canónico de TRAMITES_COLUMNS (nunca al orden en que
  // llegó `visibleColumns`, que podría venir desordenado de una preferencia guardada). Header y
  // filas reciben esta MISMA lista `visibleKeysOrdered`, calculada una sola vez aquí: es lo que
  // garantiza la alineación por construcción, sin importar cuántas columnas se oculten.
  // Orden del usuario: el de `visibleColumns` (ya viene en el orden guardado).
  const visibleDefs = visibleColumns
    .map((k) => TRAMITES_COLUMNS.find((c) => c.key === k))
    .filter((c): c is (typeof TRAMITES_COLUMNS)[number] => c !== undefined);
  const visibleKeysOrdered = visibleDefs.map((c) => c.key);
  // `<colgroup>` no admite `fr` (lo que usa `gridLayout`): los anchos en % se calculan aparte,
  // con el MISMO `visibleColumns` — así quedan alineados con `visibleDefs` por construcción.
  const colWidths = buildTramitesColWidths(visibleColumns, {
    includeSelectColumn: gridLayout.includeSelectColumn,
    widths: columnWidths.widths,
  });

  return (
    // Scroll normal de página: la tabla crece con su contenido y solo scrollea en horizontal
    // cuando las columnas visibles no caben a lo ancho. La píldora de conteo que iba aquí se
    // fundió con "Mostrando X de Y" de `PageNav` — un solo lugar para el recuento.
    <div className={`flex flex-col ${TABLA_TARJETA_640_CLS} min-[641px]:max-[1023px]:rounded-none min-[641px]:max-[1023px]:border-0 min-[641px]:max-[1023px]:bg-transparent min-[641px]:max-[1023px]:p-0 min-[641px]:max-[1023px]:shadow-none`}>
      <div className="overflow-x-auto">
        <table
          aria-label="Trámites en curso"
          className="di-tabla-tarjetas di-tabla-tarjetas--tableta"
          style={{
            // `width: 100%` + `minWidth`: la tabla ocupa SIEMPRE el ancho del contenedor y los
            // porcentajes del `<colgroup>` reparten ese ancho entre las columnas visibles. Sin el
            // 100% la tabla era shrink-to-fit y se encogía cada vez que se ocultaba una columna,
            // dejando un hueco a la derecha. El mínimo sigue mandando cuando las columnas
            // visibles no caben: ahí entra el scroll horizontal del contenedor, no celdas
            // ilegibles.
            width: '100%',
            minWidth: `${gridLayout.minWidthPx}px`,
            borderCollapse: 'separate',
            borderSpacing: '0 8px',
            tableLayout: 'fixed',
          }}
        >
          <colgroup>
            {/* Columna de selección solo cuando hay borradores ICT (si no, hueco vacío al inicio). */}
            {gridLayout.includeSelectColumn ? <col style={{ width: colWidths[0] }} /> : null}
            {visibleDefs.map((col, index) => (
              <col
                key={col.key}
                style={{
                  width: colWidths[gridLayout.includeSelectColumn ? index + 1 : index],
                }}
              />
            ))}
            <col style={{ width: colWidths[colWidths.length - 1] }} />
          </colgroup>
          <thead>
            <tr>
              {gridLayout.includeSelectColumn ? (
                <th
                  scope="col"
                  className={`${TABLA_HEADER_CELL_CLS} rounded-l-xl`}
                  style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                >
                  {/* Nombre real, no `aria-hidden`: ocultar una cabecera desalinea el recuento de
                      columnas del lector de pantalla respecto a las celdas de cada fila. */}
                  <span className="sr-only">Selección</span>
                </th>
              ) : null}
              {visibleDefs.map((col, index) => (
                <th
                  key={col.key}
                  scope="col"
                  className={`${TABLA_HEADER_CELL_CLS} ${
                    !gridLayout.includeSelectColumn && index === 0 ? 'rounded-l-xl' : ''
                  }`}
                  style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                >
                  <SortableHeaderCell
                    column={col}
                    visibleColumns={visibleColumns}
                    sortBy={sortBy}
                    sortDir={sortDir}
                    onSortChange={onSortChange}
                  />
                  <ColumnResizeHandle
                    label={col.label}
                    width={columnWidths.widths[col.key] ?? col.minPx}
                    min={Math.max(col.minPx, COLUMN_RESIZE_MIN_PX)}
                    onPreview={(px) => columnWidths.preview(col.key, px)}
                    onCommit={(px) => columnWidths.commit(col.key, px)}
                    onReset={() => columnWidths.reset(col.key)}
                  />
                </th>
              ))}
              <th
                scope="col"
                className={`${TABLA_HEADER_CELL_CLS} rounded-r-xl text-right`}
                style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
              >
                Acciones
              </th>
            </tr>
          </thead>
          <tbody>
            {paginated.map((item) => (
              <TramiteRow
                key={item.id}
                item={item}
                visibleColumns={visibleKeysOrdered}
                includeSelectColumn={gridLayout.includeSelectColumn}
                popoverOpen={openPopoverId === item.id}
                onTogglePopover={onTogglePopover}
                onClosePopover={onClosePopover}
                onTogglePriority={onTogglePriority}
                onTogglePause={onTogglePause}
                seleccionado={seleccionLote.estaSeleccionado(item.id)}
                onAlternarSeleccion={seleccionLote.alternar}
                puedeLote={puedeLote}
                onProcesar={onProcesar}
                onOpen={onOpen}
                onVerDocumentos={onVerDocumentos}
                onVerConsolidado={onVerConsolidado}
                onOpenDetalle={onOpenDetalle}
                onOpenTrackingTramite={onOpenTrackingTramite}
                onOpenIdentidadTracking={onOpenIdentidadTracking}
                puedeVerHistorialPlaca={puedeVerHistorialPlaca}
                onVerHistorialPlaca={onVerHistorialPlaca}
                isAdmin={isAdmin}
                onAdminActionSuccess={onAdminActionSuccess}
                currentTenantId={currentTenantId}
              />
            ))}
          </tbody>
        </table>
      </div>

      {/* Fuera del contenedor con scroll horizontal: la paginación no se desplaza con la tabla. */}
      <div className="flex flex-wrap items-center justify-between gap-4">
        <label className="flex items-center gap-2 pt-3 text-xs opacity-70">
          Filas por página
          <select
            value={pageSize}
            onChange={(e) => onPageSizeChange(Number(e.target.value))}
            className={PAGINACION_SELECT_CLS}
            aria-label="Filas por página"
          >
            {TAMANOS_DE_PAGINA.map((n) => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
        {/* «Mostrando 26–50 de 300»: con paginación de servidor el rango dice DÓNDE está el gestor
            dentro del universo, cosa que «25 de 300» no distingue de la primera página. */}
        <PageNav
          page={page}
          totalPages={totalPages}
          resumen={
            total === 0
              ? 'Sin trámites que mostrar'
              : `Mostrando ${(page - 1) * pageSize + 1}–${(page - 1) * pageSize + paginated.length} de ${total}`
          }
          ariaLabel="Paginación de trámites"
          onPageChange={onPageChange}
          className="flex-1"
        />
      </div>
    </div>
  );
}

/**
 * Celda de actor: nombre + la acreditación DE ESA PARTE (identidad validada o firma del baúl).
 *
 * Las dos cosas viven juntas porque la acreditación es por parte, no del trámite: teniéndolas en
 * columnas separadas el gestor leía "Firmado" y tenía que cruzar la vista a otra columna para
 * saber de quién. Unidas, la cabecera de la columna ya dice de quién es —"Vendedor",
 * "Comprador"—, así que la línea de firma no necesita repetir el rótulo.
 *
 * El nombre envuelve en vez de truncar, por el mismo motivo que la secretaría: "WILLYN SMITH
 * LONDOÑ…" no identifica a nadie, y el gestor tenía que pasar el puntero por encima para leer con
 * quién está tratando. Un nombre tiene espacios donde partirse, así que la segunda línea sale
 * natural; la fila crece lo que haga falta, como ya hace con el organismo de tránsito.
 */
function ActorCell({
  nombre,
  actores,
  rotulo,
  estado,
  identidadVencida,
  onOpenTracking,
  onOpenTrackingActor,
  desplegado = false,
  onToggleDesplegado,
}: {
  nombre: string | null | undefined;
  /**
   * ADR-0053 — todos los propietarios del lado, principal primero, con la firma de cada uno. Con 2+
   * la celda muestra al principal y un desplegable con todos; sin la lista (backend anterior) o con
   * uno solo, la celda es la de siempre.
   */
  actores?: ActorListado[] | null;
  /** Parte a la que pertenece la celda; solo se usa para nombrar la acción de trazabilidad. */
  rotulo: string;
  /** `null` = la parte YA está en la fila pero aún no tiene acreditación; se dice, no se calla. */
  estado?: FirmaParteEstado | null;
  /** Bug #15279 — la parte está pendiente porque su identidad venció. */
  identidadVencida?: boolean;
  /** Click en la acreditación → modal de tracking de identidad de esta parte. */
  onOpenTracking?: () => void;
  /**
   * ADR-0053 — click en la firma de UN copropietario del desplegable → tracking de identidad de esa
   * persona (no de todo el lado), igual que la línea de firma de la celda plegada.
   */
  onOpenTrackingActor?: (actor: ActorListado, posicion: number) => void;
  /**
   * Desplegable controlado por la fila: así el ícono «Con múltiples propietarios» de Marcas abre
   * los dos lados a la vez, y el botón de cada celda sigue abriendo solo el suyo.
   */
  desplegado?: boolean;
  onToggleDesplegado?: () => void;
}) {
  const copropietarios = (actores ?? []).filter((a) => a.nombre.trim());
  const multiples = copropietarios.length > 1;
  const texto = multiples ? copropietarios[0].nombre.trim() : nombre?.trim();
  // Sin actor en la celda no hay firma que reportar: "Sin registrar" debajo de un guion se lee
  // como una acreditación pendiente de alguien que ni siquiera está capturado todavía. Cubre los
  // dos casos de una: la parte que NO EXISTE en ese tipo de trámite (el vendedor en matrícula
  // inicial, en los tipos de OTROS) y la que todavía no se ha capturado en un borrador.
  const mostrarFirma = !!texto;
  const valor = estado ? (
    <span
      className="whitespace-nowrap text-xs font-semibold"
      style={{ color: firmaTexto(estado, identidadVencida).color }}
    >
      {firmaTexto(estado, identidadVencida).label}
    </span>
  ) : (
    <span className="whitespace-nowrap text-xs text-muted-foreground">
      Sin registrar
    </span>
  );

  // ADR-0053 — desplegable de copropietarios: cada persona con SU firma. La firma de la parte (abajo,
  // plegado) es «todos firman»; abierto se ve quién falta.
  const conmutador = multiples ? (
    <button
      type="button"
      onClick={(e) => {
        // La fila entera abre el asistente: el desplegable no debe navegar.
        e.stopPropagation();
        onToggleDesplegado?.();
      }}
      aria-expanded={desplegado}
      aria-label={
        desplegado
          ? `Ocultar los propietarios de ${rotulo}`
          : `Ver los ${copropietarios.length} propietarios de ${rotulo} y su firma`
      }
      className="mt-0.5 inline-flex min-h-[1.5rem] items-center gap-1 rounded-full border border-flit-brand/40 px-2 py-0.5 text-[11px] font-semibold text-flit-brand transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand dark:text-white/90"
    >
      <Icono nombre="abajo" className={`h-3 w-3 transition-transform ${desplegado ? 'rotate-180' : ''}`} />
      {desplegado ? 'Ocultar' : `+${copropietarios.length - 1} propietario${copropietarios.length > 2 ? 's' : ''}`}
    </button>
  ) : null;

  if (multiples && desplegado) {
    return (
      <span className="flex min-w-0 flex-col items-start gap-1">
        <ul
          className="flex w-full flex-col gap-1.5 leading-snug text-flit-primary dark:text-white/90"
          aria-label={`${rotulo}: ${copropietarios.length} propietarios`}
        >
          {copropietarios.map((a, i) => (
            // Divisoria fina entre propietarios: los nombres largos envuelven a dos líneas y, sin
            // ella, dos nombres seguidos se leían como uno solo de cuatro líneas.
            <li
              key={`${i}-${a.nombre}`}
              className={
                i > 0
                  ? 'flex w-full flex-col gap-0.5 border-t border-flit-primary/15 pt-1.5 dark:border-white/15'
                  : 'flex w-full flex-col gap-0.5'
              }
            >
              <span className="break-words">{a.nombre}</span>
              {a.firmaEstado
                ? (() => {
                    const firma = FIRMA_TEXTO[a.firmaEstado];
                    // Punto de color + texto: el color solo no puede portar el significado.
                    const contenido = (
                      <>
                        {/* Punto grande, como en FLIT 1: se lee de un vistazo al recorrer la lista. */}
                        <span
                          className="h-3 w-3 shrink-0 rounded-full"
                          style={{ background: firma.color }}
                          aria-hidden="true"
                        />
                        {firma.label}
                      </>
                    );
                    return onOpenTrackingActor ? (
                      // Mismo gesto que la firma de la celda plegada: abre el tracking de identidad,
                      // pero de ESTA persona.
                      <button
                        type="button"
                        onClick={(e) => {
                          e.stopPropagation();
                          onOpenTrackingActor(a, i + 1);
                        }}
                        aria-label={`Ver tracking de identidad de ${a.nombre}`}
                        title={`Ver tracking de identidad · ${a.nombre}`}
                        className="inline-flex items-center gap-1.5 whitespace-nowrap rounded text-xs font-semibold hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
                        style={{ color: firma.color }}
                      >
                        {contenido}
                      </button>
                    ) : (
                      <span
                        className="inline-flex items-center gap-1.5 whitespace-nowrap text-xs font-semibold"
                        style={{ color: firma.color }}
                      >
                        {contenido}
                      </span>
                    );
                  })()
                : null}
            </li>
          ))}
        </ul>
        {conmutador}
      </span>
    );
  }

  return (
    <span className="flex min-w-0 flex-col items-start gap-0.5">
      <span
        className="block w-full break-words leading-snug text-foreground"
        title={texto || undefined}
      >
        {texto || '—'}
      </span>
      {mostrarFirma ? (
        onOpenTracking ? (
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              onOpenTracking();
            }}
            aria-label={`Ver tracking de identidad de ${rotulo}`}
            title={`Ver tracking de identidad · ${rotulo}`}
            className="rounded focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
          >
            {valor}
          </button>
        ) : (
          valor
        )
      ) : null}
      {conmutador}
    </span>
  );
}

/** Fila de trámite: clickable (abre el wizard) + acciones explícitas (documentos, consolidado, Continuar/Ver). */
function TramiteRow({
  item,
  visibleColumns,
  includeSelectColumn,
  popoverOpen,
  onTogglePopover,
  onClosePopover,
  onTogglePriority,
  onTogglePause,
  seleccionado,
  onAlternarSeleccion,
  puedeLote,
  onProcesar,
  onOpen,
  onVerDocumentos,
  onVerConsolidado,
  onOpenDetalle,
  onOpenTrackingTramite,
  onOpenIdentidadTracking,
  puedeVerHistorialPlaca,
  onVerHistorialPlaca,
  isAdmin,
  onAdminActionSuccess,
  currentTenantId,
}: {
  item: InstanceSummary;
  /** Claves visibles (selector de columnas) — misma lista/orden que usa la cabecera. */
  visibleColumns: readonly string[];
  /** Debe coincidir con `gridLayout.includeSelectColumn` (pista del checkbox ICT). */
  includeSelectColumn: boolean;
  popoverOpen: boolean;
  onTogglePopover: (id: string) => void;
  onClosePopover: () => void;
  onTogglePriority: (id: string, next: boolean, tenantId: string) => void;
  /** HU #14668 (AC1) — incluye observation para el modal de Pausar/Reanudar. */
  onTogglePause: (id: string, next: boolean, tenantId: string, observation: string | null) => void;
  /** HU #13380 — la fila va en la selección única (descarga masiva y pausa ICT en lote). */
  seleccionado: boolean;
  /** HU #13380 — alterna la fila en la selección única. */
  onAlternarSeleccion: (id: string) => boolean;
  /**
   * HU #13380 — permiso de descarga masiva. Con él todas las filas llevan casilla; sin él, solo los
   * borradores ICT (para no quitarle la pausa en lote a quien no descarga).
   */
  puedeLote: boolean;
  onProcesar: (item: InstanceSummary) => void;
  onOpen: (id: string, tenantId: string) => void;
  onVerDocumentos: (item: InstanceSummary) => void;
  onVerConsolidado: (item: InstanceSummary) => void;
  /** Frente C, etapa 1 — abre el modal de detalle (trámites YA RADICADOS, estado ≠ 'borrador'). */
  onOpenDetalle: (item: InstanceSummary, opts?: OpenDetalleOptions) => void;
  onOpenTrackingTramite: (item: InstanceSummary) => void;
  onOpenIdentidadTracking: (target: {
    item: InstanceSummary;
    parte: BiometricParte;
    rotulo: string;
    /** ADR-0053 — copropietario concreto; sin él, el tracking es de toda la parte. */
    actor?: ActorTracking | null;
  }) => void;
  /** HU #12196 — el usuario tiene acceso al módulo de historial por placa (gate RBAC del dock). */
  puedeVerHistorialPlaca: boolean;
  /** HU #12196 — abre el historial de esa placa. Recibe la placa, no la fila: el historial NO se
   *  acota al trámite ni a su compañía. */
  onVerHistorialPlaca: (placa: string) => void;
  /** HU #12163 — ver doc de `TableBody`. */
  isAdmin: boolean;
  onAdminActionSuccess: () => void;
  /** HU #12362 — ver doc de `TableBody`. */
  currentTenantId: string | null;
}) {
  // HU #12362 — trámite de un cliente HIJO visto por la cabeza de red: se consulta, no se toca.
  // Ninguna acción de escritura se monta (ni deshabilitada) y la apertura va SIEMPRE al detalle.
  const consultaMode = isNetworkReadOnly(item, currentTenantId);
  const tenantNameRed = (item as { tenantName?: string | null }).tenantName ?? item.companiaNombre;
  // HU #12363 — «propio» por TENANT (no por procedencia): en el alcance de red la cabeza también
  // recibe sus propios trámites, y la celda «Cliente» tiene que decirle cuáles son suyos.
  const esFilaPropia =
    !!currentTenantId &&
    !!item.tenantId &&
    item.tenantId.trim().toLowerCase() === currentTenantId.trim().toLowerCase();
  // HU #11055 — la acción del consolidado solo existe si el expediente ya está generado (el resumen
  // trae el id del adjunto): el botón NUNCA dispara una generación.
  const consolidadoDisponible = !!item.consolidadoAttachmentId;
  // HU #12196 — placa de la fila, normalizada. Vacía en borradores que aún no la tienen asignada.
  const placaDeLaFila = (item.placa ?? '').trim().toUpperCase();
  // ICT (paridad v1) — solo los borradores originados por ICT son pausables/seleccionables.
  const isIctDraft = item.origin === 'ict' && item.estado === 'borrador';
  // HU #10350 — un borrador finalizado muestra un chip async ("Pendiente validación"/"Pendiente
  // firma"/"Listo para radicar"); el resto usa el chip base de estado. `ready` promueve la acción a
  // "Radicar" cuando la identidad ya quedó aprobada y los gates están listos.
  const async = asyncStatus(item);
  const chip = async?.chip ?? estadoChip(item.estado, item.rejectedFrom);
  // HU #11668 — solo los chips derivados de la identidad llevan ayuda; el chip base de estado
  // (radicado, entregado…) no habla de acreditación y no debe crecerle un tooltip.
  const ayudaIdentidad = async?.ayuda ?? null;
  const isDraft = item.estado === 'borrador';
  // Abre el ASISTENTE (editable) en vez del detalle de solo lectura. Además del borrador, cubre la
  // subsanación: el estado sigue siendo `rechazado`, pero el trámite se está corrigiendo, y tanto
  // "Re-radicar" como "Cancelar la subsanación" solo existen dentro del asistente.
  const abreAsistente =
    !consultaMode && (isDraft || !!item.subsanacionActiva || item.estado === 'subsanacion');
  // HU #12362 — en consulta la acción es SIEMPRE «Ver»: aunque el borrador del hijo tenga la
  // identidad aprobada y `canSubmit`, la cabeza no radica por él (eso es escritura).
  const actionLabel = consultaMode
    ? 'Ver'
    : async?.ready
      ? 'Radicar'
      : abreAsistente
        ? 'Continuar'
        : 'Ver';
  const actionIcon = consultaMode ? ICONO_OJO : async?.ready ? ICONO_DOCUMENTO : abreAsistente ? ICONO_AVANCE : ICONO_OJO;
  /**
   * "Pausado" y el sub-estado de revocatoria podían apilarse bajo el chip de Estado sin
   * jerarquía entre ellos — se muestra UNO SOLO, el de mayor prioridad. Revocatoria primero
   * (es lo accionable: alguien espera una decisión o acaba de recibirla), Pausado después
   * (bloquea el trámite). El resto sigue disponible en el detalle.
   *
   * ADR-0059 retiró la nota de placa de esta terna: el sub-estado de placa ya no existe como
   * dato aparte, ahora es el propio `estado` y lo dice el chip principal.
   */
  const muestraRevocacion =
    !!item.revocationRequestStatus && item.revocationRequestStatus !== 'aprobada';
  const muestraPausado = !muestraRevocacion && !!item.isPaused;
  // ADR-0059 — «Enviar al OT» solo en asignado: la placa ya está y la pelota es del gestor.
  const puedeEnviarAlOt = !consultaMode && item.estado === 'asignado';
  // HU #12163 — acciones avanzadas del administrador (Cambiar estado, Anular, Consolidado,
  // Reenviar validación, Reasignar gestor), gateadas por permiso (AC1) y por estado (AC2).
  const { items: adminActionItems, modals: adminActionModals } = useAdminTramiteAcciones({
    item,
    isAdmin,
    onChanged: onAdminActionSuccess,
    consultaMode,
  });
  const actionItems: ActionsMenuItem[] = [
    {
      key: 'abrir',
      label: actionLabel,
      icon: actionIcon,
      // ICT — si está pausado, handleOpen abre el modal de confirmación antes de continuar.
      onSelect: () => handleOpen(),
    },
    // ICT (paridad v1) — pausar/reanudar como acción del menú (solo borradores origin='ict').
    // HU #14668 (AC1): ahora abre un modal con textarea de observación en vez de toglear al instante.
    ...(isIctDraft && !consultaMode
      ? [
          {
            key: 'pausa',
            label: item.isPaused ? 'Reanudar' : 'Pausar',
            icon: item.isPaused ? ICONO_AVANCE : ICONO_PAUSA,
            onSelect: () => {
              setPauseObservacion(item.pausedObservation ?? '');
              setPauseSubmitError(null);
              setPauseActionModal({ next: !item.isPaused });
            },
          },
        ]
      : []),
    ...(puedeEnviarAlOt
      ? [
          {
            key: 'enviar-al-ot',
            label: 'Enviar al OT',
            icon: ICONO_CHECK,
            attention: true,
            onSelect: () => onProcesar(item),
          },
        ]
      : []),
    // HU #11054 — documentos del expediente sin entrar al wizard.
    // HU #12362 — en modo consulta se OMITE: el panel abre vistas previas prefirmadas y descargas
    // por la ruta propia; los documentos de la red solo se consultan desde el detalle (AC3, #12411).
    ...(!consultaMode
      ? [
          {
            key: 'documentos',
            label: 'Ver documentos',
            icon: ICONO_DOCUMENTO,
            onSelect: () => onVerDocumentos(item),
          },
        ]
      : []),
    // HU #12196 — atajo al historial de ESTA placa. Se OMITE por completo si el usuario no tiene
    // el módulo (`historial-placa` fuera de sus módulos navegables): enseñar un destino al que el
    // gate va a rebotar no informa de nada, solo promete acceso.
    //
    // Con permiso pero sin placa (un borrador puede no tenerla todavía) sí aparece, DESHABILITADA
    // y con motivo: aquí el atajo no está prohibido, es que ese trámite aún no tiene por dónde
    // consultarlo. Ocultarlo dejaría al gestor buscando una acción que en otras filas sí está;
    // navegar con la placa vacía abriría el módulo a preguntar por nada.
    ...(puedeVerHistorialPlaca
      ? [
          {
            key: 'historial-placa',
            label: 'Ver historial de la placa',
            icon: ICONO_RELOJ,
            disabled: !placaDeLaFila,
            disabledReason: 'Este trámite todavía no tiene placa asignada.',
            onSelect: () => onVerHistorialPlaca(placaDeLaFila),
          },
        ]
      : []),
    // HU #11055 — el negocio pidió la acción "sólo visible si ya se encuentra generado": se OMITE
    // cuando no hay consolidado, en vez de mostrarse deshabilitada. Así nunca dispara una generación.
    ...(consolidadoDisponible && !consultaMode
      ? [
          {
            key: 'consolidado',
            label: COPY.A12,
            icon: ICONO_ARCHIVO,
            onSelect: () => onVerConsolidado(item),
          },
        ]
      : []),
    // HU #12163 — gestión avanzada del administrador, anexada al final del menú de la fila.
    ...adminActionItems,
  ];
  const subsanacionCount = item.subsanacionCount ?? 0;
  const enSubsanacion = !!item.subsanacionActiva;
  // Mejora (Épica #14914): el motivo del rechazo ya vive en su columna «Motivo del rechazo»; el aviso queda solo
  // para la subsanación (en curso o ya hecha).
  const showRejectPopover = enSubsanacion || subsanacionCount > 0;
  const popoverBtnRef = useRef<HTMLButtonElement>(null);
  const iconColor = enSubsanacion ? 'var(--badge-warning-fg)' : 'var(--destructive)';

  // ICT — abrir/continuar un trámite PAUSADO pide confirmación primero (modal FLIT, no confirm nativo):
  // recordar reanudarlo para poder radicarlo.
  const [confirmPauseOpen, setConfirmPauseOpen] = useState(false);
  // HU #14668 (AC1) — modal de Pausar/Reanudar con observación.
  const [pauseActionModal, setPauseActionModal] = useState<{ next: boolean } | null>(null);
  const [pauseObservacion, setPauseObservacion] = useState('');
  const [pauseSubmitting, setPauseSubmitting] = useState(false);
  const [pauseSubmitError, setPauseSubmitError] = useState<string | null>(null);
  // Frente C, etapa 1 (Tramites.tsx:222 de la propuesta) — borrador → asistente; radicado → modal
  // de detalle, sin navegar. `isPaused` solo aplica a borradores ICT, así que el chequeo de pausa
  // queda intacto dentro de esa rama.
  //
  // La subsanación entra por `abreAsistente`: mandarla al detalle dejaba al gestor sin forma de
  // terminar ni de cancelar lo que él mismo activó.
  const handleOpen = () => {
    if (!abreAsistente) {
      onOpenDetalle(item);
      return;
    }
    if (item.isPaused) {
      setConfirmPauseOpen(true);
      return;
    }
    onOpen(item.id, item.tenantId);
  };

  // Contenido de cada columna de DATOS (todo menos Selección/Acciones, que son estructurales),
  // indexado por la misma clave que usa el selector de columnas. Se define aparte del JSX para
  // poder renderizar SOLO las visibles, en el orden canónico de TRAMITES_COLUMNS, con un único
  // `.map` — así la fila queda alineada con la cabecera por construcción (ambas parten de
  // `gridTemplateColumns` calculado por TableBody a partir del mismo `visibleColumns`).
  // Celdas COMPUESTAS — `radicado`, `placa` y `tramite` apilan el dato de otra columna SOLO si esa
  // columna está oculta. Al activarla desde el selector, el dato se muda a su propia columna en vez
  // de aparecer dos veces. Es lo que permite adoptar el layout del diseño sin romper las
  // preferencias de columnas ya guardadas por cada usuario.
  const shows = (key: string) => visibleColumns.includes(key);

  // ADR-0053 — desplegables de copropietarios de la fila. Cada celda abre el suyo; el ícono
  // «Con múltiples propietarios» de Marcas abre (o cierra) los dos a la vez.
  const [propietariosAbiertos, setPropietariosAbiertos] = useState({ vendedor: false, comprador: false });
  // Mismo criterio que LogQxLink: la píldora Quipux enlaza al LOG QX solo a quien puede leerlo.
  const { permissions: permisosUsuario, isSuperAdmin: esSuperAdminFila } = usePermissions();
  const puedeVerLogQx = esSuperAdminFila || permisosUsuario.includes(LOG_QX_READ_PERMISSION);
  const alternarPropietarios = (lado: 'vendedor' | 'comprador') =>
    setPropietariosAbiertos((prev) => ({ ...prev, [lado]: !prev[lado] }));
  const alternarTodosLosPropietarios = () =>
    setPropietariosAbiertos((prev) => {
      const abrir = !(prev.vendedor && prev.comprador);
      return { vendedor: abrir, comprador: abrir };
    });

  const cellsByKey: Record<string, React.ReactNode> = {
    radicado: (
      <span className="flex min-w-0 flex-col gap-0.5">
        <span className="flex min-w-0 items-center gap-2">
          {/* HU #10536 — estrella de prioridad: toggle in-line (no navega la fila).
              HU #12362 — en modo consulta la estrella es solo informativa: no hay botón. */}
          {consultaMode ? (
            item.prioritario ? (
              <Icono
                nombre="medalla"
                className="h-4 w-4 shrink-0"
                style={{ color: 'var(--badge-warning-fg)' }}
                etiqueta="Trámite prioritario"
              />
            ) : null
          ) : (
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              onTogglePriority(item.id, !item.prioritario, item.tenantId);
            }}
            aria-pressed={item.prioritario}
            aria-label={
              item.prioritario
                ? `Quitar prioridad al trámite ${item.referenceNumber}`
                : `Marcar como prioritario el trámite ${item.referenceNumber}`
            }
            title={item.prioritario ? 'Prioritario — clic para quitar' : 'Marcar como prioritario'}
            className="inline-flex min-h-[1.5rem] min-w-[1.5rem] shrink-0 items-center justify-center rounded-md p-0.5 transition hover:bg-flit-brand/10 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            <Icono nombre="medalla" className="h-4 w-4" style={
                item.prioritario
                  ? { color: 'var(--badge-warning-fg)', fill: 'var(--badge-warning-fg)' }
                  : { color: 'var(--color-flit-primary)', opacity: 0.3 }
              } />
          </button>
          )}
          {/* Acceso por teclado/lector de pantalla a la fila: el `<tr>` ya no es focuseable (una
              tabla semántica no puede tener `role="button"` en la fila), así que el radicado
              lleva el mismo `handleOpen`/aria-label de antes en un botón real. El aspecto en
              reposo no cambia: mismo font-mono font-semibold, subrayado solo al interactuar. */}
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              handleOpen();
            }}
            aria-label={`Abrir trámite ${item.referenceNumber}`}
            // Propuesta: «Abrir» como enlace. El radicado es el control que abre el trámite, así que
            // lleva el azul de acción con subrayado al pasar.
            className="min-h-[1.5rem] min-w-0 truncate align-middle font-mono font-semibold text-[color:var(--di-action)] underline-offset-2 hover:underline focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-2"
          >
            {item.referenceNumber}
          </button>
        </span>
        {/* HU #12362 — distintivo perceptible sin depender del color: texto + icono, y el nombre
            del cliente hijo dueño del trámite cuando viaja en la fila. */}
        {consultaMode ? (
          <span className="flex min-w-0 flex-wrap items-center gap-1.5">
            <StatusBadge
              tone="neutral"
              ariaLabel={`${ETIQUETA_SOLO_CONSULTA}: trámite de un cliente de la red`}
              label={
                <span className="inline-flex items-center gap-1">
                  <Icono nombre="ojo" className="h-3 w-3" />
                  {ETIQUETA_SOLO_CONSULTA}
                </span>
              }
            />
            {tenantNameRed ? (
              <span className="block truncate text-[10px] opacity-70" title={tenantNameRed}>
                {tenantNameRed}
              </span>
            ) : null}
          </span>
        ) : null}
        {!shows('fechaCreacion') ? (
          <span className="block truncate text-[10px] opacity-55">
            Creación: {shortDate(item.createdAt)}
          </span>
        ) : null}
        {!shows('fechaActualizacion') && item.updatedAt ? (
          <span className="block truncate text-[10px] opacity-55">
            Actualización: {shortDate(item.updatedAt)}
          </span>
        ) : null}
      </span>
    ),
    // Vehículo: placa, VIN y marca/modelo apilados. Los tres identifican el MISMO objeto, así que
    // se leen juntos; en columnas separadas había que barrer la fila a lo ancho para reconocerlo.
    // Los dos apilados son CONDICIONALES: si el gestor enciende su columna de desglose, el dato se
    // muda allí en vez de salir dos veces.
    placa: (
      <span className="flex min-w-0 flex-col gap-0.5">
        {/* Propuesta: la placa de la fila es la placa amarilla (`Placa` de @flit/ui), con el texto tal
            cual viene. Sin placa, el guion. */}
        {item.placa ? (
          <Placa placa={item.placa} className="self-start" />
        ) : (
          <span className="block truncate font-mono font-semibold tracking-wider text-foreground">—</span>
        )}
        {/* El VIN no envuelve: es un token de 17 caracteres sin espacios y partirlo en dos líneas
            no ayuda a compararlo de un vistazo. El piso de la columna cabe los 17 enteros. */}
        {!shows('vin') ? (
          <span className="block truncate font-mono text-xs text-muted-foreground">
            {item.vin ?? '—'}
          </span>
        ) : null}
        {/* La marca sí envuelve: "SUZUKI GIXXER 250" cortado a "SUZUKI GIXX…" deja de decir qué
            vehículo es. */}
        {!shows('vehiculo') ? (
          <span
            className="block break-words leading-snug text-[10px] opacity-55"
            title={vehiculo(item)}
          >
            {vehiculo(item)}
          </span>
        ) : null}
      </span>
    ),
    // UNA columna para las firmas de AMBAS partes, como en el diseño. La acreditación (identidad
    // validada o firma del baúl) es POR PARTE, así que la celda lleva una línea por cada una con
    // su rótulo: dos chips sueltos no dirían de quién es cada firma.
    //
    // Qué partes aparecen depende del tipo de trámite: el traspaso tiene vendedor y comprador; la
    // matrícula inicial no tiene vendedor, así que se muestra solo el comprador en lugar de gastar
    // una línea en un "No aplica" repetido en todas las filas.
    // El chip de estado se inyecta más abajo (solo si la columna `estado` está oculta), para
    // reutilizar EXACTAMENTE la misma celda —popover de rechazo incluido— en vez de duplicarla.
    // Pedido del usuario (2026-09-16): el progreso de pasos ya NO se apila aquí ni se muda a
    // ninguna otra celda por defecto — solo informa mientras el trámite se está armando
    // (Borrador/Preparado); en cuanto pasa a Entregado es SIEMPRE X/X (completo) y competía sin
    // aportar nada con el chip de Estado, que es el dato que sí importa en esa etapa. Sigue
    // disponible como columna propia («Paso», grupo Desglose adicional) para quien la active.
    tramite: (
      <span
        className="block min-w-0 break-words leading-snug text-xs font-semibold text-foreground"
        // Los nombres de OTROS son largos («Levantamiento de prenda») y la celda es angosta, así
        // que envuelven en vez de cortarse: es el rótulo que distingue un trámite de otro. El
        // `title` se conserva para el caso extremo de una palabra sola más ancha que la celda.
        title={tramiteLabel(item)}
      >
        {tramiteLabel(item)}
      </span>
    ),
    propietario: (
      <ActorCell
        nombre={item.vendedorNombre}
        actores={item.vendedoresActores}
        desplegado={propietariosAbiertos.vendedor}
        onToggleDesplegado={() => alternarPropietarios('vendedor')}
        rotulo="Vendedor"
        estado={item.firmaVendedorEstado}
        identidadVencida={parteConIdentidadVencida(item, 'vendedor')}
        onOpenTracking={() =>
          onOpenIdentidadTracking({ item, parte: 'vendedor', rotulo: 'Vendedor' })
        }
        onOpenTrackingActor={(actor, posicion) => {
          const ordinal = actor.ordinal ?? posicion;
          onOpenIdentidadTracking({
            item,
            parte: 'vendedor',
            rotulo: `Vendedor ${ordinal}`,
            actor: { ordinal, numeroDocumento: actor.numeroDocumento ?? null, nombre: actor.nombre },
          });
        }}
      />
    ),
    comprador: (
      <ActorCell
        nombre={item.compradorNombre}
        actores={item.compradoresActores}
        desplegado={propietariosAbiertos.comprador}
        onToggleDesplegado={() => alternarPropietarios('comprador')}
        rotulo="Comprador"
        estado={item.firmaCompradorEstado}
        identidadVencida={parteConIdentidadVencida(item, 'comprador')}
        onOpenTracking={() =>
          onOpenIdentidadTracking({ item, parte: 'comprador', rotulo: 'Comprador' })
        }
        onOpenTrackingActor={(actor, posicion) => {
          const ordinal = actor.ordinal ?? posicion;
          onOpenIdentidadTracking({
            item,
            parte: 'comprador',
            rotulo: `Comprador ${ordinal}`,
            actor: { ordinal, numeroDocumento: actor.numeroDocumento ?? null, nombre: actor.nombre },
          });
        }}
      />
    ),
    vin: (
      <span className="block truncate font-mono text-xs text-muted-foreground">
        {item.vin ?? '—'}
      </span>
    ),
    vehiculo: (
      <span
        className="block break-words leading-snug text-foreground"
        title={vehiculo(item)}
      >
        {vehiculo(item)}
      </span>
    ),
    paso: (
      <span className="block min-w-0">
        {/* Barra de avance del prototipo (`.avance`) pintada como fondo de la cifra: sin marcado
            nuevo; el ancho sale del mismo pasoActual/totalPasos que ya se muestra. */}
        <span
          className="block pb-2 font-mono text-xs text-muted-foreground"
          style={
            item.totalPasos
              ? {
                  background: `var(--di-gradient-brand) left bottom / ${Math.min(100, Math.round((100 * (item.pasoActual ?? 0)) / item.totalPasos))}% 6px no-repeat, linear-gradient(var(--di-surface-sunken), var(--di-surface-sunken)) left bottom / 100% 6px no-repeat`,
                }
              : undefined
          }
        >
          {item.pasoActual}/{item.totalPasos}
        </span>
        <span className="block truncate text-[10px] opacity-55">
          {stepLabel(item)}
        </span>
      </span>
    ),
    estado: (
      <span className="relative flex min-w-0 flex-col items-start gap-1">
        <span className="flex min-w-0 flex-wrap items-center gap-1.5">
          <button
            type="button"
            onClick={(e) => {
              e.stopPropagation();
              onOpenDetalle(item, { panel: 'timeline' });
            }}
            aria-label={`Ver línea de tiempo de ${item.referenceNumber}`}
            title={`Ver línea de tiempo de ${item.referenceNumber}`}
            className="rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
          >
            {ayudaIdentidad ? (
              <IdentidadChip
                chip={chip}
                ayuda={ayudaIdentidad}
                tipId={`identidad-ayuda-${item.id}`}
              />
            ) : esRechazadoDesdePreasignacion(item.estado, item.rejectedFrom) ? (
              /* ADR-0059 — el distintivo va en DOS líneas: el chip dice «Rechazado» (mismo ancho que
                 cualquier otro estado, sin invadir la columna vecina) y el origen va debajo, en el
                 mismo tono. El nombre accesible sigue siendo el completo. */
              <span className="flex flex-col items-start gap-0.5">
                <StatusBadge
                  className={estadoChipClass(item.estado)}
                  label={estadoLabel(item.estado)}
                  ariaLabel={chip.label}
                  icono={ESTADO_ICONO[item.estado as EstadoTramite]}
                  bg={chip.bg}
                  color={chip.color}
                  border={chip.border}
                />
                <span className="text-[11px] font-medium leading-none" style={{ color: chip.color }}>
                  desde Preasignación
                </span>
              </span>
            ) : (
              <StatusBadge
                className={estadoChipClass(item.estado)}
                label={chip.label}
                icono={ESTADO_ICONO[item.estado as EstadoTramite]}
                bg={chip.bg}
                color={chip.color}
                border={chip.border}
              />
            )}
          </button>
          {showRejectPopover ? (
          <div className="relative shrink-0">
            <button
              ref={popoverBtnRef}
              type="button"
              onClick={(e) => {
                e.stopPropagation();
                onTogglePopover(item.id);
              }}
              aria-expanded={popoverOpen}
              aria-haspopup="dialog"
              aria-label={`Ver subsanación de ${item.referenceNumber}`}
              title="Ver subsanación"
              className="inline-flex min-h-[1.5rem] min-w-[1.5rem] items-center justify-center rounded-md p-0.5 transition hover:bg-[var(--badge-danger-bg)] focus:outline-none focus-visible:ring-2 focus-visible:ring-destructive"
            >
              <Icono nombre="alerta" className="h-3.5 w-3.5" style={{ color: iconColor }} />
            </button>
            {popoverOpen ? (
              <PopoverFlotante
                anchorRef={popoverBtnRef}
                onClose={(devolverFoco) => {
                  onClosePopover();
                  if (devolverFoco) popoverBtnRef.current?.focus();
                }}
                ariaLabel={`Subsanación de ${item.referenceNumber}`}
                style={{ borderColor: 'var(--badge-danger-border)' }}
              >
                {enSubsanacion || subsanacionCount > 0 ? (
                  <div className="flex flex-wrap gap-1.5">
                    {enSubsanacion ? (
                      <span
                        {...etiquetaKit('warning')}
                      >
                        <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                        En subsanación
                      </span>
                    ) : null}
                    {subsanacionCount > 0 ? (
                      <span
                        {...etiquetaKit('purple')}
                      >
                        <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
                        Subsanado ×{subsanacionCount}
                      </span>
                    ) : null}
                  </div>
                ) : null}
              </PopoverFlotante>
            ) : null}
          </div>
        ) : null}
        </span>
        {/* ICT — "Pausado" (solo texto, sin ícono): apilado bajo el estado; no invade Organismo.
            Solo se pinta si no hay revocatoria activa (ver `muestraPausado` — uno a la vez). */}
        {muestraPausado ? (
          <span
            {...etiquetaKit('neutral', { className: 'shrink-0' })}
            title={item.pausedObservation ?? 'Trámite pausado'}
            aria-label={
              item.pausedObservation
                ? `Trámite pausado: ${item.pausedObservation}`
                : 'Trámite pausado'
            }
          >
            <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
            Pausado
          </span>
        ) : null}
        {/* Feature #12565 — indicativo de revocatoria en la fila. Icono + texto, no un StatusBadge
            sólido: junto al chip de Estado principal, un segundo pill del mismo peso visual competía
            por la atención en vez de leerse como algo secundario. Incluye `rechazada`: sin esto, un
            intento rechazado no dejaba NINGÚN rastro en el listado (el trámite vuelve a verse como un
            Aprobado cualquiera). `aprobada` se excluye explícitamente: es el estado del intento MÁS
            RECIENTE (el backend ya no lo filtra antes de ordenar por intento), pero ese desenlace ya
            se ve solo — el trámite pasa a Revocado — y mostrar "Revocatoria aprobada" al lado sería
            ruido, no información nueva. Es la de MAYOR prioridad del grupo (`muestraRevocacion`):
            gana sobre "Pausado" y sobre la nota de placa. */}
        {muestraRevocacion ? (
          <span
            className="inline-flex items-center gap-1 text-[11px] font-semibold"
            style={{ color: revocationRequestListColor(item.revocationRequestStatus) }}
            title={`Sub-estado de revocatoria: ${revocationRequestListLabel(item.revocationRequestStatus)}`}
          >
            <Icono nombre="devolucion" className="h-3 w-3" />
            {revocationRequestListLabel(item.revocationRequestStatus)}
          </span>
        ) : null}
      </span>
    ),
    fechaCreacion: (
      <span className="block font-mono text-xs text-muted-foreground">
        {shortDate(item.createdAt)}
      </span>
    ),
    // Sin modificaciones desde que se creó ⇒ no hay fecha de actualización que mostrar.
    fechaActualizacion: (
      <span className="block font-mono text-xs text-muted-foreground">
        {item.updatedAt ? shortDate(item.updatedAt) : '—'}
      </span>
    ),
    // Sin `truncate`: el nombre del organismo se lee entero o no sirve de nada — cortado a
    // "SECRETARIA DISTRITAL DE…" no distingue una secretaría de otra, que es justo para lo que
    // está la columna. Envuelve en varias líneas; la fila crece lo que haga falta.
    secretaria: (
      <span className="block text-xs leading-snug text-balance break-words text-foreground">
        {item.organismoTransito ?? '—'}
      </span>
    ),
    // Gestor = empresa que radica + persona que la operó. Sustituye a la antigua columna
    // "Compañía" del SuperAdmin: era exactamente la misma razón social, sin la persona. El
    // filtro por compañía sigue existiendo (arriba), y ahora todos los perfiles ven el dato.
    // Envuelven las dos líneas: una razón social cortada a "Empresa Demo S.A…" y un operador a
    // "Radicador Empresa De…" no distinguen a una compañía o a una persona de otra, que es
    // justo para lo que está la columna. Mismo criterio que la secretaría y los actores.
    gestor: (
      <span className="block min-w-0">
        <span
          className="block break-words leading-snug text-xs font-semibold text-foreground"
          title={item.companiaNombre ?? undefined}
        >
          {item.companiaNombre ?? '—'}
        </span>
        <span
          className="block break-words leading-snug text-[10px] opacity-55"
          title={item.gestorNombre ?? undefined}
        >
          {item.gestorNombre ?? '—'}
        </span>
      </span>
    ),
    fuente: (
      <span className="block truncate text-xs text-foreground">
        {FUENTE_LABEL[item.fuente ?? 'dashboard']}
      </span>
    ),
    // HU #12363 (AC3) — solo se pinta con el alcance de red. Nombre del cliente dueño del trámite
    // y, debajo, si es propio o de la red: la distinción va en TEXTO, no solo en el color ni en el
    // distintivo «Solo consulta» de la celda de radicado.
    cliente: (
      <span className="block min-w-0" data-testid={`tramite-cliente-${item.id}`}>
        <span
          className="block break-words leading-snug text-xs font-semibold text-foreground"
          title={tenantNameRed ?? undefined}
        >
          {tenantNameRed ?? '—'}
        </span>
        <span className="block truncate text-[10px] opacity-55">
          {esFilaPropia ? ETIQUETA_CLIENTE_PROPIO : ETIQUETA_CLIENTE_HIJO}
        </span>
      </span>
    ),
    // HU #12183 — marcas de prenda y transformación. INFORMATIVAS: no son botones, no filtran y no
    // ordenan (la cabecera de esta columna tampoco lleva orden, ver `sort` en la definición).
    //
    // El guion no es decoración: una celda vacía se lee como un dato que falta —o como una fila que
    // no cargó bien— y no como «este trámite no tiene ninguna de las dos».
    //
    // Cada ícono lleva su rótulo en `alt` y en `title`: el color es lo único que los distingue a
    // simple vista, y el color no puede ser el único portador del significado.
    // Feature #12276 (HU #12312) — «Confirmado en RUNT»: SÍ, NO o «—». Sin tooltip, sin contador,
    // sin marca: al cliente no se le explica el porqué (decisión de producto); eso vive en el
    // Historial de plataforma. El guion cubre el «no consultado» y los trámites no aprobados.
    // HU #14744 — «Dígito de placa»: «Todos» y «Matrículas» (ver `applyTodosYMatriculasColumns`); vacía en filas que no son matrícula.
    digitoPlaca: <span data-testid="tramite-digito-placa">{digitoPlacaLabelDeFila(item)}</span>,
    // Mejora sobre la marcha (Épica #14914) — «Motivo del rechazo», mismo render que la bandeja del OT.
    motivoRechazo: <MotivoRechazoCelda rechazado={item.estado === 'rechazado'} motivo={item.ultimoRechazoMotivo} testIdPrefix="tramite" />,
    confirmadoRunt: (
      <span className="flex items-center">
        {item.runtConfirmed === 'yes' || item.runtConfirmed === 'no' ? (
          <span
            data-testid="tramite-confirmado-runt"
            {...etiquetaKit(item.runtConfirmed === 'yes' ? 'success' : 'warning')}
          >
            <span className={ETIQUETA_PUNTO_CLS} aria-hidden="true" />
            {item.runtConfirmed === 'yes' ? 'SÍ' : 'NO'}
          </span>
        ) : (
          <span className="text-xs text-muted-foreground">—</span>
        )}
      </span>
    ),
    marcas: (
      <span className="flex flex-wrap items-center gap-1.5">
        {marcasDe(item).length === 0 && !quipuxMarca(item) ? (
          <span className="text-xs text-muted-foreground">—</span>
        ) : (
          marcasDe(item).map((marca) =>
            marca.id === 'multiples-propietarios' ? (
              // Atajo de fila: abre (o cierra) a la vez los propietarios de vendedor y comprador.
              // Es la única marca accionable; las demás siguen siendo informativas.
              <button
                key={marca.id}
                type="button"
                onClick={(e) => {
                  // La fila entera abre el asistente: este clic solo despliega.
                  e.stopPropagation();
                  alternarTodosLosPropietarios();
                }}
                aria-expanded={propietariosAbiertos.vendedor && propietariosAbiertos.comprador}
                title={`${marca.label} — clic para ver a todos con su firma`}
                className="shrink-0 rounded-full transition hover:scale-110 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1"
              >
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img
                  src={marca.src}
                  alt={`${marca.label}: ver propietarios y su firma`}
                  width={26}
                  height={26}
                  className="h-[26px] w-[26px]"
                />
              </button>
            ) : (
              /* eslint-disable-next-line @next/next/no-img-element */
              <img
                key={marca.id}
                src={marca.src}
                alt={marca.label}
                title={marca.label}
                width={26}
                height={26}
                className="h-[26px] w-[26px] shrink-0"
              />
            ),
          )
        )}
        {(() => {
          // Etiqueta PLANA y pequeña (no la cinta del chip de estado, para no competir con él): dice
          // en qué punto de Quipux está el trámite. Solo «Falló» lleva tono de alerta.
          const quipux = quipuxMarca(item);
          if (!quipux) return null;
          const tono = quipux.tono;
          const base =
            'inline-flex shrink-0 items-center whitespace-nowrap rounded border px-1.5 py-px text-[11px] font-semibold leading-4';
          const estilo = {
            color: `var(--badge-${tono}-fg)`,
            borderColor: `color-mix(in srgb, var(--badge-${tono}-border) ${tono === 'danger' ? 55 : 30}%, transparent)`,
            backgroundColor: tono === 'danger' ? 'var(--badge-danger-bg)' : 'transparent',
          };
          if (!puedeVerLogQx) {
            return (
              <span
                data-testid="tramite-marca-quipux"
                title={quipux.ayuda}
                aria-label={quipux.texto}
                className={base}
                style={estilo}
              >
                {quipux.texto}
              </span>
            );
          }
          // Con envío: directo a la trazabilidad (el querystring lleva el filtro para que «volver»
          // regrese a la bandeja de este trámite). Sin envío (en cola): bandeja filtrada.
          const conEnvio = Boolean(item.quipuxEnvioId);
          const destino = conEnvio ? 'la trazabilidad en el Log QX' : 'el Log QX';
          return (
            <a
              data-testid="tramite-marca-quipux"
              href={
                conEnvio
                  ? `/log-qx/${item.quipuxEnvioId}?instanceId=${item.id}`
                  : `/?m=log-qx&instanceId=${item.id}`
              }
              title={`${quipux.ayuda} — clic para ver ${destino}`}
              aria-label={`${quipux.texto}: ver ${destino}`}
              onClick={(e) => {
                // La fila entera abre el asistente: este clic solo lleva al Log QX.
                e.stopPropagation();
              }}
              className={`${base} cursor-pointer no-underline hover:brightness-95 focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand focus-visible:ring-offset-1`}
              style={estilo}
            >
              {quipux.texto}
            </a>
          );
        })()}
      </span>
    ),
  };

  // Composición del layout del diseño: con la columna `estado` oculta, su celda —chip, popover de
  // rechazo/subsanación, "Pausado" y sub-estado de placa— se apila dentro de "Trámite / Estado".
  // Se REUTILIZA la celda ya construida en vez de escribir una segunda versión, para que ambas
  // rutas no puedan divergir.
  if (!shows('estado')) {
    cellsByKey.tramite = (
      <span className="flex min-w-0 flex-col items-start gap-1">
        {cellsByKey.tramite}
        {cellsByKey.estado}
      </span>
    );
  }

  // Ajuste 2026-11-10 — la fila ya NO abre el trámite: un clic en cualquier celda (para seleccionar
  // y copiar una placa, un nombre o un documento) abría el asistente/detalle. Solo el botón del
  // radicado abre (ver cellsByKey.radicado), además de «Ver»/«Continuar» del menú Acciones.
  return (
    <tr
      className={`group bg-[var(--di-surface-elevated)] text-xs [&>td]:bg-[var(--di-surface-elevated)] ${TABLA_ROW_HOVER_CLS}`}
    >
      {/* ICT — checkbox de selección solo si la tabla reservó la pista (hay borradores ICT). Como
          <tr> no admite border-radius, el borde/radio de "tarjeta" vive en cada <td>. */}
      {includeSelectColumn ? (
        <td
          className="rounded-l-xl border-y border-l border-[color:var(--di-border)] px-4 py-3 align-middle"
          onClick={(e) => e.stopPropagation()}
        >
          {/* HU #13380 — UNA casilla por fila: la misma selección sirve a la descarga masiva y a la
              pausa ICT en lote (antes había dos casillas idénticas y se confundían con «Pausado»). */}
          {puedeLote || isIctDraft ? (
            <CasillaFilaLote
              radicado={item.referenceNumber}
              seleccionado={seleccionado}
              onAlternar={() => onAlternarSeleccion(item.id)}
              ariaLabel={etiquetaCasillaFila(item.referenceNumber, {
                puedeLote,
                soloConsultaIct: isIctDraft && consultaMode,
              })}
              title={
                isIctDraft && consultaMode
                  ? 'Solo consulta: queda excluido de la pausa en lote'
                  : undefined
              }
            />
          ) : null}
        </td>
      ) : null}
      {/* Selector de columnas: solo se renderizan las visibles, en el orden canónico de
          TRAMITES_COLUMNS — la misma lista/orden que usa la cabecera (TableBody). */}
      {visibleColumns.map((key, index) => (
        <td
          key={key}
          // Excepción aprobada del rediseño: en celular la fila se lee como tarjeta y cada celda
          // muestra el nombre de su columna desde `data-label` (styles/tramites-propuesta.css).
          data-label={ETIQUETA_COLUMNA[key]}
          className={`border-y border-[color:var(--di-border)] px-4 py-3 align-middle text-xs ${
            !includeSelectColumn && index === 0 ? 'border-l rounded-l-xl' : ''
          }`}
        >
          {cellsByKey[key]}
        </td>
      ))}
      {/* La fila entera navega al wizard, así que las acciones detienen la propagación en un
          envoltorio: el menú no recibe el evento y no hay que filtrarlo acción por acción.
          Se conserva el `ActionsMenu` que introdujo el subflujo de placa (HU #11037): las acciones
          de documentos y consolidado entran como ítems suyos, en vez de montar un segundo grupo de
          botones en la misma celda. */}
      <td
        className="rounded-r-xl border-y border-r border-[color:var(--di-border)] px-4 py-3 text-right align-middle"
        onClick={(e) => e.stopPropagation()}
        onKeyDown={(e) => e.stopPropagation()}
      >
        <ActionsMenu
          ariaLabel={`Acciones del trámite ${item.referenceNumber}`}
          items={actionItems}
          attention={puedeEnviarAlOt}
          attentionHint="Pendiente por enviar al OT: la placa ya está asignada"
        />
      </td>
      {/* ICT — confirmación FLIT (Modal con blur/overlay/CTA degradado) al continuar un trámite
          pausado. `Modal` se porta vía `createPortal` a `document.body`: no llega a insertarse
          como hijo real del `<tr>` en el DOM, así que no rompe la validez de la tabla. */}
      <Modal
        open={confirmPauseOpen}
        onClose={() => setConfirmPauseOpen(false)}
        title="Trámite pausado"
        icono="pausa"
        iconBg="var(--color-flit-primary)"
        description={`Trámite ${item.referenceNumber}`}
        size="sm"
      >
        <p className="text-sm text-muted-foreground">
          Este trámite está <strong>pausado</strong>. Recuerda reanudarlo (despausarlo) para poder
          radicarlo. ¿Deseas continuar de todos modos?
        </p>
        <div className="mt-5 flex justify-end gap-2">
          <button
            type="button"
            onClick={() => setConfirmPauseOpen(false)}
            className="rounded-full border border-border px-4 py-1.5 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={() => {
              setConfirmPauseOpen(false);
              onOpen(item.id, item.tenantId);
            }}
            className="rounded-full px-4 py-1.5 text-xs font-semibold text-white transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
            style={{ background: 'var(--di-gradient-action)' }}
          >
            Continuar de todos modos
          </button>
        </div>
      </Modal>

      {/* HU #14668 (AC1) — modal Pausar/Reanudar con observación. Se porta a document.body igual que el
          modal de confirmación de pausa: no rompe la validez de la tabla. */}
      <Modal
        open={pauseActionModal !== null}
        onClose={() => { if (!pauseSubmitting) setPauseActionModal(null); }}
        title={pauseActionModal?.next ? 'Pausar trámite' : 'Reanudar trámite'}
        icono={pauseActionModal?.next ? 'pausa' : 'avance'}
        iconBg={pauseActionModal?.next ? 'var(--color-flit-primary)' : 'var(--color-flit-brand)'}
        description={`Trámite ${item.referenceNumber}`}
        size="sm"
        busy={pauseSubmitting}
        footer={
          <div className="flex justify-end gap-2">
            <button
              type="button"
              onClick={() => setPauseActionModal(null)}
              disabled={pauseSubmitting}
              className="rounded-full border border-border px-4 py-1.5 text-xs font-semibold text-foreground transition hover:bg-secondary focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
            >
              Cancelar
            </button>
            <button
              type="button"
              disabled={pauseSubmitting}
              onClick={async () => {
                if (!pauseActionModal) return;
                setPauseSubmitting(true);
                setPauseSubmitError(null);
                try {
                  await onTogglePause(
                    item.id,
                    pauseActionModal.next,
                    item.tenantId,
                    pauseObservacion.trim() || null,
                  );
                  setPauseActionModal(null);
                } catch {
                  setPauseSubmitError('No se pudo completar la acción. Verifica tu conexión e intenta de nuevo.');
                } finally {
                  setPauseSubmitting(false);
                }
              }}
              className="rounded-full px-4 py-1.5 text-xs font-semibold text-white transition focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
              style={{ background: 'linear-gradient(135deg,var(--color-flit-brand),var(--color-flit-tech))' }}
            >
              {pauseSubmitting ? 'Procesando…' : 'Confirmar'}
            </button>
          </div>
        }
      >
        {pauseSubmitError ? (
          <InlineAlert tone="warning" title="Error" className="mb-3">
            {pauseSubmitError}
          </InlineAlert>
        ) : null}
        {/* HU #14668: observación editable al pausar y al reanudar (vacío permitido). */}
        <div>
          {!pauseActionModal?.next ? (
            <p className="mb-3 text-sm text-muted-foreground">
              ¿Confirmas que deseas <strong>reanudar</strong> este trámite? Puedes ajustar la observación.
            </p>
          ) : null}
          <label
            htmlFor={`pause-obs-${item.id}`}
            className="mb-1 block text-sm font-medium text-foreground"
          >
            Observación{' '}
            <span className="font-normal text-muted-foreground">(opcional)</span>
          </label>
          <textarea
            id={`pause-obs-${item.id}`}
            rows={4}
            maxLength={250}
            value={pauseObservacion}
            onChange={(e) => setPauseObservacion(e.target.value)}
            disabled={pauseSubmitting}
            placeholder={
              pauseActionModal?.next
                ? 'Escribe una observación para este trámite pausado…'
                : 'Observación al reanudar (opcional)…'
            }
            className="w-full resize-none rounded-lg border border-border bg-background px-3 py-2 text-sm text-foreground placeholder:text-muted-foreground focus:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand disabled:opacity-50"
            autoFocus
          />
          <p className="mt-0.5 text-right text-[11px] text-muted-foreground">
            {pauseObservacion.length}/250
          </p>
        </div>
      </Modal>

      {/* HU #12163 — modales de las acciones administrativas avanzadas (Cambiar estado, Anular,
          Consolidado, Reenviar validación, Reasignar gestor). Igual que `Modal` arriba, se portan a
          `document.body` (createPortal): no rompen la validez de la tabla. */}
      {adminActionModals}
    </tr>
  );
}
