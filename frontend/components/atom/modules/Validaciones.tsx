'use client';

import { etiquetaKit } from '@flit/ui/StatusBadge';
import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from 'react';
import { Icono } from "@flit/ui/Icono";
import { iconoComo } from "@flit/ui/iconoComo";
import { ActionsMenu, type ActionsMenuItem } from '@/components/atom/ActionsMenu';
import { ModuleTitle } from './ModuleTitle';
import { SectionTabs } from '@/components/atom/SectionTabs';
import { ValidacionesManuales } from './ValidacionesManuales';
import { NovedadesValidaciones } from './NovedadesValidaciones';
import { CampanaIncidencias } from './CampanaIncidencias';
import { getManualReviewClient } from '@/lib/api/manual-review-client';
import { COPY } from '@/lib/copy/copy-catalog';

/** H1 canónico del módulo Identidad (HU #12699 / A17). El id SPA permanece `validaciones`. */
export const IDENTIDAD_MODULE_TITLE = COPY.A17;
import { StatusBadge, type StatusTone } from '@/components/atom/StatusBadge';
import { ValidacionesFiltrosBar } from './ValidacionesFiltrosBar';
import {
  ESTADO_EN_CURSO,
  buildPersonApiFilters,
  describeIdentityFilter,
  hasActiveValidacionesFilters,
  toUiFilters,
  type IdentityFilterCondition,
  type ValidacionesUiFilters,
} from '@/lib/identidad/validaciones-filtros';
import { FiltrosChipsTira, rangoDePeriodo } from '@/components/operacion/TramitesFiltrosBar';
import { controlCls } from '@/components/operacion/tramites-control-styles';
import { Pagination } from '@/components/atom/Pagination';
import { CarLoader, CarLoaderModal } from '@/components/atom/CarLoader';
import {
  TABLA_HEADER_BG,
  TABLA_HEADER_CELL_CLS,
  TABLA_HEADER_FG,
  TABLA_ROW_HOVER_CLS,
  TABLA_TARJETA_CLS,
} from '@/components/atom/table-styles';
import { ColumnSelector } from '@/components/atom/ColumnSelector';
import { SearchableSelect } from '@/components/atom/SearchableSelect';
import { useUiPreferences } from '@/hooks/useUiPreferences';
import { ColumnResizeHandle, useColumnWidths, type ColumnWidthsState } from '@/components/atom/ColumnResizeHandle';
import { useNetworkScope } from '@/hooks/useNetworkScope';
import { NetworkScopeSelector } from '@/components/operacion/NetworkScopeSelector';
import { NetworkScopeBadge } from '@/components/operacion/NetworkScopeBadge';
import {
  ETIQUETA_SOLO_CONSULTA,
  isNetworkReadOnly,
  isScopeRejection,
} from '@/lib/tramites/network-scope';
import { identidadVencidaSinTramite, PersonIdentityDetailDrawer } from './PersonIdentityDetailDrawer';
import { DatosDesdeTramiteDialog } from './DatosDesdeTramiteDialog';
import { MANUAL_ESTADO_META, admiteEdicionDeDatos, enlaceDetalleManual } from '@/lib/identity/manual-flow';
import { FranjaEstados, type FranjaItem } from '@/components/operacion/FranjaEstados';
import { ESTADO_CHIP_STYLES, ESTADO_ICONO, estadoAcentoVar } from '@/lib/tramites/estados';
import { puedeGestionarIdentidad } from '@/lib/identity/permisos-modulo';
import { useSearchParams } from 'next/navigation';
import {
  PrevalidacionForm,
  PrevalidacionSuccessPanel,
  type PrevalidacionReuseInfo,
} from './PrevalidacionForm';
import {
  parseRateLimitDetail,
  PrevalidacionEditForm,
  PrevalidacionResendResultPanel,
  type RateLimitInfo,
} from './PrevalidacionEditForm';
import {
  ALL_TENANTS,
  setActiveTramitesTenant,
  tramitesClient,
  TramitesApiError,
} from '@/lib/api/tramites-client';
import { superadminClient, type CompanyItem } from '@/lib/api/superadmin-client';
import { getToken } from '@/lib/api/client';
import { decodeJwtPayload, hasPermission, isAdminCompany, isSuperAdmin } from '@/lib/auth/jwt';
import { useToast } from '@/components/admin/Toast';
import { ADMIN_TRAMITE_PERMISSIONS } from '@/lib/tramites/admin-tramite-permissions';
import { VencerIdentidadModal } from '@/components/operacion/VencerIdentidadModal';
import { ReenviarValidacionIdentidadModal } from '@/components/operacion/ReenviarValidacionIdentidadModal';
import {
  MAX_REENVIOS,
  estadoAdmiteReenvio,
  esTerminalRecuperable,
  modoReenvio,
  motivoReenvioBloqueado,
  rondasDeFila,
} from '@/lib/identity/reenvio-validacion';
import type {
  BiometricEstado,
  BiometricParte,
  BiometricValidation,
  BiometricValidationStats,
  EditarPrevalidacionResult,
  IniciarPrevalidacionResult,
  StuckIdentityValidation,
  StuckIdentityValidationsResponse,
  TenantBiometricPerson,
  TenantBiometricValidation,
} from '@/lib/api/types/procedure-runtime';
import { familiaLabel } from '@/lib/api/types/familia-labels';

import { ZONA_COLOMBIA, formatFechaHora } from '@/lib/format/date';
import { useTamanoDePagina } from '@/components/atom/usePaginacion';
import { buttonClass } from '@flit/ui/Button';
import {
  DIALOGO_FRANJA_CIRCULO,
  DIALOGO_PANEL,
} from '@/components/operacion/dialogo-propio';
import { MODAL_CABECERA_CLS, MODAL_CERRAR_CLS, MODAL_TITULO_CLS, MODAL_VELO_CLS } from "@flit/ui/Modal";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { useTrampaFoco } from "@flit/ui/useTrampaFoco";

const ICONO_VENCIDO = iconoComo("vencido");
const ICONO_RUTA = iconoComo("ruta");
/**

 * Módulo ÚNICO de Identidad: validaciones y prevalidaciones viven aquí (antes había una pantalla
 * aparte, /tramites/prevalidaciones, hoy retirada). Vista transversal del tenant AGRUPADA POR PERSONA
 * (GET /api/v1/tramites/biometric-validations/by-person): una fila por documento, sin repetir la misma
 * cédula, cubriendo tanto las prevalidaciones standalone como las validaciones nacidas de un trámite.
 * Provider-aware (mock | kyverum).
 *
 * El desglose POR VALIDACIÓN (cada intento, con su bitácora de envío, reenvío, aprobación o rechazo)
 * vive en el detalle de la persona — Acciones → Ver proceso — no en esta grilla.
 *
 * Crear una prevalidación se hace desde el botón "Nueva prevalidación" de esta misma pantalla. Si el
 * documento ya tiene una validación en vuelo en el tenant, NO se crea otra: se reutiliza la existente
 * (actualizando el correo si viene distinto) y se reenvía el enlace — ver PrevalidacionForm.
 *
 * AC8 — 4 estados de UI: Cargando (skeleton accesible), Error (role="alert"), Vacío (mensaje
 * explícito) y Lleno (KPIs + tabla). WCAG 2.1 AA: aria-labels por fila, foco visible, anuncios a
 * lectores de pantalla.
 *
 * Auto-refresco en vivo (fase 2): la grilla se actualiza sola cada AUTO_REFRESH_MS con los filtros
 * vigentes para reflejar los cambios que el backend persiste vía webhook/outbox de Kyverum, sin que el
 * gestor pulse "Actualizar" (que sigue disponible). Pausa cuando la pestaña no está visible.
 */

const ESTADO_META: Record<BiometricEstado, { label: string; shortLabel?: string; tone: StatusTone }> = {
  enviado: { label: 'Enviado', tone: 'info' },
  en_proceso: { label: 'En proceso', tone: 'warning' },
  aprobado: { label: 'Aprobado', tone: 'success' },
  rechazado: { label: 'Rechazado', tone: 'danger' },
  expirado: { label: 'Expirado', tone: 'neutral' },
  pendiente_envio: { label: 'Pendiente de envío', shortLabel: 'Por enviar', tone: 'info' },
  error_envio: { label: 'Error de envío', shortLabel: 'Falló el envío', tone: 'danger' },
  ...MANUAL_ESTADO_META,
};

const PROVIDER_LABEL: Record<string, string> = {
  mock: 'Simulado',
  kyverum: 'Kyverum',
  manual: 'Manual',
};

/** Formatea una fecha ISO a texto legible (es-CO). Devuelve el ISO crudo si no parsea. */
function formatFecha(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return formatFechaHora(d);
}

/** Formatea una fecha ISO solo a día (es-CO), sin hora. Para aprobación/expiración de la vigencia. */
function formatFechaCorta(iso: string | null | undefined): string {
  if (!iso) return '';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return formatFechaHora(d);
}

/**
 * Enmascara el documento dejando visibles solo los últimos 4. CF-04 (Feature #11004, HU #11006)
 * retira el enmascarado de la TABLA principal de Validaciones (D3 — documento completo); este
 * helper se conserva solo para el banner de eventos atascados (observabilidad de dead-letter, fuera
 * del alcance de D3, que limita el documento/correo completos a "las tablas").
 */
function maskDoc(tipoDoc: string, documento: string): string {
  const tail = documento.length > 4 ? documento.slice(-4) : documento;
  const masked = documento.length > 4 ? `••••${tail}` : tail;
  return `${tipoDoc} ${masked}`.trim();
}

/**
 * Presentación de los días de vigencia restantes de una validación aprobada: color de urgencia
 * (verde holgado, ámbar por vencer, rojo vencida) + etiqueta. La vigencia es de 30 días desde la
 * aprobación; el backend ya calcula los días (0 = vencida). Null cuando la validación no está aprobada.
 */
function vigenciaBadge(dias: number | null): { label: string; color: string; bg: string; tono: 'danger' | 'warning' | 'success' } | null {
  if (dias == null) return null;
  if (dias <= 0) return { label: 'Vencida', color: 'var(--badge-danger-fg)', bg: 'var(--badge-danger-bg)', tono: 'danger' };
  if (dias <= 7) {
    return {
      // Sin los días: no caben en la columna y se montan sobre la siguiente (se ven en el detalle).
      label: 'Por vencer',
      color: 'var(--badge-warning-fg)',
      bg: 'var(--badge-warning-bg)',
      tono: 'warning',
    };
  }
  return { label: 'Vigente', color: 'var(--badge-success-fg)', bg: 'var(--badge-success-bg)', tono: 'success' };
}

/** Cadencia del auto-refresco en vivo de la grilla (fase 2). 15 s: fresco sin presionar el backend. */
const AUTO_REFRESH_MS = 15_000;

/** Tabla para recordar «Filas por página» en la sesión (estándar de toda tabla, HU #13917). */
const CLAVE_TABLA = 'identidad.validaciones';

/** Retardo del buscador: se aplica al dejar de teclear, como hacía el panel anterior. */
const SEARCH_DEBOUNCE_MS = 300;

/**
 * HU #12707 — columnas de la grilla. «Compañía» no se elige: aparece sola cuando la vista abarca más
 * de una compañía (SuperAdmin; red de la cabeza) y siempre en primer lugar. «Acciones» tampoco.
 */
const IDENTIDAD_COLUMNS = [
  { key: 'tramite', label: 'Trámite', width: 'minmax(0,1.5fr)' },
  { key: 'persona', label: 'Persona', width: 'minmax(0,1.25fr)' },
  { key: 'documento', label: 'Documento', width: 'minmax(0,1.1fr)' },
  { key: 'correo', label: 'Correo', width: 'minmax(0,1.2fr)' },
  // Peso 1.7 + chip compacto (text-xs): con `table-fixed` los estados largos van en una sola línea y caben sin montarse sobre Score.
  { key: 'estado', label: 'Estado', width: 'minmax(0,1.7fr)' },
  { key: 'rondas', label: 'Rondas', width: 'minmax(0,0.7fr)' },
  { key: 'score', label: 'Score', width: 'minmax(0,0.6fr)' },
  { key: 'registro', label: 'Registro', width: 'minmax(0,1.1fr)' },
  { key: 'aprobacion', label: 'Aprobación', width: 'minmax(0,1fr)' },
  { key: 'vigencia', label: 'Vigencia', width: 'minmax(0,1.2fr)' },
  { key: 'enlace', label: 'Enlace vigente', width: 'minmax(0,1.2fr)' },
] as const;
type IdentidadColumnKey = (typeof IDENTIDAD_COLUMNS)[number]['key'] | 'compania';
const IDENTIDAD_COLUMN_KEYS = IDENTIDAD_COLUMNS.map((c) => c.key);
const COMPANIA_COLUMN = { key: 'compania', label: 'Compañía', width: 'minmax(0,1.4fr)' } as const;
const ACCIONES_WIDTH = 'minmax(0,0.9fr)';
/** HU #14741 — claves cuyo ancho puede guardarse: las del catálogo y la columna de compañía. */
const IDENTIDAD_WIDTH_KEYS: readonly string[] = [...IDENTIDAD_COLUMN_KEYS, 'compania'];
/** HU #14741 — piso (px) al ajustar el ancho de una columna con el tirador. */
const IDENTIDAD_COL_MIN_PX = 80;
/** HU #14741 — ancho de referencia (px) de una columna sin ajustar, solo para `aria-valuenow`. */
const IDENTIDAD_COL_DEFAULT_PX = 140;

/**
 * Estados en los que la validación sigue EN VUELO: la persona todavía no terminó el proceso, así que
 * el enlace de captura sirve. En cualquier otro estado el enlace ya no funciona aunque el backend lo
 * siga devolviendo (el endpoint agrupado no lo anula en estados terminales, a diferencia del plano).
 */
const ESTADOS_EN_VUELO: readonly BiometricEstado[] = ['enviado', 'en_proceso', 'pendiente_envio'];

/**
 * ¿Hay un enlace de captura REALMENTE utilizable? Exige las tres condiciones: que exista, que la
 * validación siga en vuelo y que el enlace no haya vencido. Gobierna la celda "Enlace" (Sí/No).
 * Bug #14674: el enlace en sí nunca se pinta ni se copia en la UI; solo se indica si hay uno vigente.
 */
function tieneEnlaceUtilizable(r: TenantBiometricValidation, now: number): boolean {
  if (!r.captureUrl || r.expired) return false;
  if (!ESTADOS_EN_VUELO.includes(r.status)) return false;
  if (!r.linkExpiresAt) return true;
  const vence = new Date(r.linkExpiresAt).getTime();
  return Number.isNaN(vence) || vence > now;
}

// La regla de «Reenviar» (estado admitido, terminal recuperable, tope/cooldown) vive en
// `lib/identity/reenvio-validacion.ts`: la comparten este menú de Acciones y el botón del detalle.

/** Estado de cooldown/tope de una fila, rastreado en memoria por la sesión de esta pantalla. */
interface ResendMeta {
  count: number;
  cooldownUntil: number | null;
}

/** Datos mínimos para pre-cargar "Nueva prevalidación" a partir de una fila `aprobado` y vencida. */
interface PrefillNueva {
  documentType?: string;
  documentNumber?: string;
  name?: string;
  email?: string;
}

/** Resultado de un reenvío (manual, automático al editar el correo, o por documento ya existente). */
interface ResendResultState {
  email: string;
  queued?: boolean;
  /** Rondas tras el reenvío y su máximo (las mismas de la columna Rondas). Ausentes en el flujo manual. */
  usados?: number;
  max?: number;
  /** Bug #15314 — `false` = enlace manual nuevo cuyo correo no salió. */
  enlaceManualEnviado?: boolean | null;
  /** Por qué se reenvió sin crear nada (documento ya existente); ausente en el reenvío manual. */
  notice?: string;
}

/**
 * Módulo Validaciones. Para el Super Admin añade la pestaña «Validaciones manuales» (Épica #13202, HU-C5) con el
 * contador de pendientes de revisión, junto a la lista actual, que no cambia; el resto de roles ve exactamente la
 * lista de siempre, sin pestañas y sin ninguna llamada al listado manual.
 */
export function Validaciones() {
  const [esSuperAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  if (!esSuperAdmin) return <ValidacionesLista />;
  return <ValidacionesSuperAdmin />;
}

/** Tamaño mínimo que acepta el backend (10): basta para leer `total` sin traer filas de más. */
const PENDIENTES_PAGE_SIZE = 10;

function ValidacionesSuperAdmin() {
  // Enlace profundo (`?m=validaciones&tab=manuales&manual=<id>`): `useSearchParams` también refleja los
  // `history.pushState/replaceState` de la propia app, así que el acceso desde el detalle de Identidad no recarga.
  const params = useSearchParams();
  const manualParam = params?.get('manual') || null;
  const tabParam = params?.get('tab') || null;
  const quiereManuales = tabParam === 'manuales' || manualParam !== null;
  const [pestana, setPestana] = useState<'validaciones' | 'manuales'>(quiereManuales ? 'manuales' : 'validaciones');
  const enlaceKey = `${tabParam ?? ''}|${manualParam ?? ''}`;
  const [enlaceVisto, setEnlaceVisto] = useState(enlaceKey);
  // Ajuste durante el render: un enlace profundo nuevo activa la pestaña manual (no se vuelve a forzar sin cambio).
  if (enlaceKey !== enlaceVisto) {
    setEnlaceVisto(enlaceKey);
    if (quiereManuales) setPestana('manuales');
  }
  const limpiarManual = useCallback(() => {
    const url = new URL(window.location.href);
    if (!url.searchParams.has('manual')) return;
    url.searchParams.delete('manual');
    window.history.replaceState(window.history.state, '', `${url.pathname}${url.search}${url.hash}`);
  }, []);
  const [pendientes, setPendientes] = useState<number | undefined>(undefined);
  const [refreshSignal, setRefreshSignal] = useState(0);

  const cargarPendientes = useCallback((signal?: AbortSignal) => {
    getManualReviewClient()
      .listManual({ page: 1, pageSize: PENDIENTES_PAGE_SIZE, status: 'pendiente_revision_manual' }, signal)
      .then((res) => {
        if (!signal?.aborted) setPendientes(res.total);
      })
      .catch(() => {
        if (!signal?.aborted) setPendientes(undefined); // sin cifra antes que una cifra falsa
      });
  }, []);

  useEffect(() => {
    const ctrl = new AbortController();
    cargarPendientes(ctrl.signal);
    return () => ctrl.abort();
  }, [cargarPendientes]);

  // El contador de pendientes se mantiene al día solo (llegan capturas de clientes sin que nadie toque nada).
  useEffect(() => {
    const tick = () => {
      if (document.visibilityState === 'visible') cargarPendientes();
    };
    const id = window.setInterval(tick, AUTO_REFRESH_MS);
    document.addEventListener('visibilitychange', tick);
    return () => {
      window.clearInterval(id);
      document.removeEventListener('visibilitychange', tick);
    };
  }, [cargarPendientes]);

  /** Algo cambió (aprobar, rechazar, activar, regenerar): contador y grilla de «Validaciones» se refrescan ya. */
  const refrescarTodo = useCallback(() => {
    cargarPendientes();
    setRefreshSignal((n) => n + 1);
  }, [cargarPendientes]);

  return (
    <ValidacionesLista
      refreshSignal={refreshSignal}
      onListChanged={cargarPendientes}
      renderTabs={(lista) => (
        <SectionTabs
          ariaLabel="Secciones de validaciones"
          active={pestana}
          onChange={(id) => {
            setPestana(id);
            refrescarTodo(); // al cambiar de pestaña se ve siempre el dato actual
          }}
          tabs={[
            { id: 'validaciones', label: 'Validaciones', content: <div className="flex flex-col gap-4">{lista}</div> },
            {
              id: 'manuales',
              label: 'Validaciones manuales',
              count: pendientes,
              countLabel: 'por revisar',
              title: 'Por revisar: capturas del cliente que esperan aprobación o rechazo',
              content: (
                <ValidacionesManuales
                  onChanged={refrescarTodo}
                  openId={manualParam}
                  onDetailClose={limpiarManual}
                />
              ),
            },
          ]}
        />
      )}
    />
  );
}

function ValidacionesLista({
  renderTabs,
  refreshSignal = 0,
  onListChanged,
}: {
  renderTabs?: (lista: ReactNode) => ReactNode;
  /** Sube cuando algo cambió fuera de la lista (p. ej. se aprobó una validación manual): la lista se refresca ya. */
  refreshSignal?: number;
  /** La lista cambió por una acción del detalle (activar/regenerar el flujo manual): quien monta refresca el contador. */
  onListChanged?: () => void;
} = {}) {
  // HU #12706/#12707 — el admin FLIT ve por defecto TODAS las compañías («Todas») y puede acotar a una.
  // El alcance del listado y de las incidencias viaja EXPLÍCITO en cada llamada (`listTenant`): ya no se
  // fija global con `setActiveTramitesTenant`, porque en «Todas» cada fila es de una compañía distinta.
  // El tenant activo del cliente solo se fija mientras está abierto un drawer, formulario o modal de UNA
  // fila (`openForTenant`), para que sus llamadas internas salgan con la compañía de ESA fila (AC6).
  // Para un usuario de compañía nada de esto cambia: el backend le impone su tenant desde el JWT.
  const [isFlitAdmin] = useState(() => isSuperAdmin(decodeJwtPayload(getToken())));
  // HU #12164 — mismo permiso `AdminTramiteReenviarValidacion` (catálogo HU #12157) que gatea la
  // acción homónima del Dashboard de Trámites (`AdminTramiteAcciones.tsx`, HU #12163): AC1 exige que
  // el módulo de Validaciones ofrezca EXACTAMENTE la misma acción, no una paralela sin permiso. Mismo
  // idioma que `isFlitAdmin` de arriba (lee el JWT directo) en vez de `usePermissions()`, que trae
  // roles/tenant que esta pantalla no necesita.
  const [puedeReenviarValidacionAdmin] = useState(() => {
    const payload = decodeJwtPayload(getToken());
    return isSuperAdmin(payload) || hasPermission(payload, ADMIN_TRAMITE_PERMISSIONS.reenviarValidacion);
  });
  // Bug #15279 — reenviar la validación propia de un mandatario: los mismos roles que en su administración.
  const [puedeReenviarMandatario] = useState(() => {
    const payload = decodeJwtPayload(getToken());
    return isSuperAdmin(payload) || isAdminCompany(payload);
  });
  // D1 (plan «Actualizar estado» con Verify) — solo quien GESTIONA el módulo consulta al proveedor desde el
  // detalle de persona; con solo lectura el botón recarga. Misma regla que `RequireIdentityModuleManage`.
  const [puedeGestionarModulo] = useState(() => puedeGestionarIdentidad(decodeJwtPayload(getToken())));
  const { show: showToast } = useToast();
  const [companies, setCompanies] = useState<CompanyItem[] | null>(null);
  // '' = «Todas las compañías» (solo SuperAdmin).
  const [companyId, setCompanyId] = useState<string>('');
  const [incidenciasOpen, setIncidenciasOpen] = useState(false);

  // Alcance de las lecturas transversales: el SuperAdmin pide «todas» (sin header) o una compañía; el
  // resto no pasa nada y el cliente cae a su tenant (el backend lo impone igual).
  const listTenant = isFlitAdmin ? companyId || ALL_TENANTS : undefined;
  const listTenantRef = useRef(listTenant);
  listTenantRef.current = listTenant;
  // «Todas»: la vista mezcla compañías, así que se pinta la columna Compañía y las acciones de lote
  // (reintentar todas las incidencias) necesitan una compañía elegida.
  const viendoTodas = isFlitAdmin && companyId === '';

  // HU #12709 — alcance de red de la cabeza (Concesión / Marca Blanca), con preferencia PROPIA del
  // módulo. Para quien no es administrador de una cabeza (Radicador, hija, sin red, SuperAdmin) el hook
  // no hace ninguna petición y el alcance es siempre «Mi compañía» (AC6).
  // Mismo idioma que `isFlitAdmin`: el tenant del JWT, leído una vez.
  const [callerTenantId] = useState<string | null>(() => decodeJwtPayload(getToken())?.tenant_id ?? null);
  const red = useNetworkScope('identidad.scope');
  // AC7 — la red respondió 403/404 (freno `group_read_scope`, red deshecha): se vuelve a «Mi compañía»
  // sin mostrar un fallo con reintento.
  const [redNoDisponible, setRedNoDisponible] = useState(false);
  const networkActive = red.networkActive && !redNoDisponible;
  const networkChild = networkActive ? red.scope.childTenantId : undefined;
  const networkRef = useRef({ active: networkActive, child: networkChild });
  networkRef.current = { active: networkActive, child: networkChild };
  const showCompanyColumn = isFlitAdmin || networkActive;
  /** AC3 — fila de una compañía hija vista por la cabeza: solo consulta (las propias conservan acciones). */
  const esSoloConsulta = useCallback(
    (tenantId: string | undefined) => networkActive && isNetworkReadOnly({ tenantId }, callerTenantId),
    [networkActive, callerTenantId],
  );

  const [persons, setPersons] = useState<TenantBiometricPerson[] | null>(null);
  const [stats, setStats] = useState<BiometricValidationStats | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [fetching, setFetching] = useState(false);
  const [hasLoadedOnce, setHasLoadedOnce] = useState(false);
  const [lastUpdatedAt, setLastUpdatedAt] = useState<Date | null>(null);
  // Eventos de identidad ATASCADOS (dead-letter) + ids que se están reencolando.
  // HU #11268 — cuatro estados del panel: loading / error / vacío / lleno.
  const [stuck, setStuck] = useState<StuckIdentityValidationsResponse | null>(null);
  const [stuckLoading, setStuckLoading] = useState(true);
  const [stuckError, setStuckError] = useState<string | null>(null);
  const [requeuing, setRequeuing] = useState<Set<string>>(() => new Set());
  const [requeuingAll, setRequeuingAll] = useState(false);
  // HU #11273 — historial multi-validación por persona. HU #12707 — con la compañía de la fila: la
  // misma cédula puede estar en dos compañías.
  const [personDetail, setPersonDetail] = useState<{
    documentType: string;
    documentNumber: string;
    tenantId?: string;
    /** HU #12709 — persona de una hija vista por la cabeza: detalle por la ruta de red, en lectura. */
    soloConsulta?: boolean;
    /** Fila «Mandatario»: historial de la validación propia del mandatario, aparte y en lectura. */
    mandatario?: boolean;
  } | null>(null);

  // Gestión de prevalidaciones, absorbida de la pantalla retirada /tramites/prevalidaciones.
  const [showForm, setShowForm] = useState(false);
  const [prefillNueva, setPrefillNueva] = useState<PrefillNueva | undefined>(undefined);
  // HU #12707 (AC7) — en «Todas», «Nueva prevalidación» pide primero la compañía.
  const [pickingCompanyForNew, setPickingCompanyForNew] = useState(false);
  const [successResult, setSuccessResult] = useState<IniciarPrevalidacionResult | null>(null);
  const [editingRow, setEditingRow] = useState<TenantBiometricValidation | null>(null);
  // Bug #15314 — «Editar» sobre una validación de trámite: solo informa dónde se corrige.
  const [datosTramiteRow, setDatosTramiteRow] = useState<TenantBiometricValidation | null>(null);
  // Confirmación de envío. Dos modos con endpoints distintos:
  //   'resend' — prevalidación standalone: mismo registro, token nuevo (POST .../resend).
  //   'retry'  — validación de un trámite terminada mal: lanza una validación NUEVA para esa parte
  //              (POST /instances/{id}/biometric), igual que el botón "Reintentar" del wizard. Sin
  //              esto, un rechazo o un vencimiento dejaba el trámite sin salida desde este módulo.
  const [confirmAction, setConfirmAction] = useState<{
    row: TenantBiometricValidation;
    mode: 'resend' | 'retry';
  } | null>(null);
  useBloqueoScroll(Boolean(confirmAction));
  const [resendSubmitting, setResendSubmitting] = useState(false);
  const [resendConfirmError, setResendConfirmError] = useState<string | null>(null);
  const [resendResult, setResendResult] = useState<ResendResultState | null>(null);
  const [resendMeta, setResendMeta] = useState<Record<string, ResendMeta>>({});
  const [liveMessage, setLiveMessage] = useState('');

  // HU #12164 (AC1) — fila de trámite cuyo reenvío administrativo (HU #12161, mismo mecanismo del
  // Dashboard) está en curso. Distinto de `confirmAction`: ese es el reenvío/reintento STANDALONE
  // de este módulo (D12); este abre el modal completo de `AdminTramiteAcciones` con selector de
  // validación + correo, reutilizado tal cual.
  const [adminReenviarRow, setAdminReenviarRow] = useState<TenantBiometricValidation | null>(null);
  // HU #13825 — fila cuya identidad se va a vencer (modal de confirmación).
  const [vencerRow, setVencerRow] = useState<TenantBiometricValidation | null>(null);

  // Tick ligero para refrescar la etiqueta "disponible en N min" sin depender de una acción del
  // usuario. No es una fuente de datos — solo fuerza el recálculo del cooldown en pantalla.
  const [nowTick, setNowTick] = useState(() => Date.now());
  useEffect(() => {
    const t = window.setInterval(() => setNowTick(Date.now()), 15_000);
    return () => window.clearInterval(t);
  }, []);

  // Paginación server-side (el listado ya NO se topa a 500; se navega por páginas).
  const [page, setPage] = useState(1);
  // Tamaño recordado en la sesión; se lee sin efecto (mismo patrón que Trámites).
  const [pageSize, recordarPageSize] = useTamanoDePagina(CLAVE_TABLA);
  const [total, setTotal] = useState(0);
  // Total de personas SIN el filtro de estado: la franja no cambia sus cifras al pulsar una de ellas.
  const [totalSinEstado, setTotalSinEstado] = useState(0);
  const pageRef = useRef(page);
  pageRef.current = page;
  const pageSizeRef = useRef(pageSize);
  pageSizeRef.current = pageSize;

  // HU #12707 — barra de Trámites. Borrador (lo que se está eligiendo en los popovers) vs. aplicado (lo
  // que se consulta). El buscador aplica solo tras un retardo; Periodo y «+ Filtro», con «Aplicar».
  const [search, setSearch] = useState('');
  const [appliedSearch, setAppliedSearch] = useState('');
  const [periodo, setPeriodo] = useState<string>('Sin periodo');
  const [rangoPropioDesde, setRangoPropioDesde] = useState('');
  const [rangoPropioHasta, setRangoPropioHasta] = useState('');
  const [appliedPeriodo, setAppliedPeriodo] = useState<{
    label: string;
    range: { desde: string; hasta: string } | null;
  }>({ label: 'Sin periodo', range: null });
  const [draftCondiciones, setDraftCondiciones] = useState<IdentityFilterCondition[]>([]);
  const [appliedCondiciones, setAppliedCondiciones] = useState<IdentityFilterCondition[]>([]);
  const applied = useMemo<ValidacionesUiFilters>(
    () => toUiFilters(appliedSearch, appliedPeriodo.range, appliedCondiciones),
    [appliedSearch, appliedPeriodo, appliedCondiciones],
  );

  // HU #12707 — columnas elegidas por el usuario (persistidas en el servidor, scope propio).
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
  } = useUiPreferences('identidad.columns', IDENTIDAD_COLUMN_KEYS, {
    catalog: IDENTIDAD_COLUMN_KEYS,
    addedSinceLegacy: ['rondas'],
  });
  // HU #14741 — anchos que el usuario fijó arrastrando el borde de la cabecera (compañía incluida).
  const columnWidths = useColumnWidths(savedWidths, IDENTIDAD_WIDTH_KEYS, setSavedWidth, resetSavedWidth);
  const tableColumns = useMemo<IdentidadColumnKey[]>(() => {
    const elegidas = visibleColumns.filter((k): k is IdentidadColumnKey =>
      (IDENTIDAD_COLUMN_KEYS as readonly string[]).includes(k),
    );
    return showCompanyColumn ? ['compania', ...elegidas] : elegidas;
  }, [visibleColumns, showCompanyColumn]);

  // Refs para el auto-refresco: el intervalo lee lo último sin re-suscribirse y se evitan carreras.
  const appliedRef = useRef(applied);
  appliedRef.current = applied;
  const personsRef = useRef(persons);
  personsRef.current = persons;
  const fetchingRef = useRef(false);
  const reqIdRef = useRef(0);

  const load = useCallback(
    async (uiFilters: ValidacionesUiFilters, opts?: { background?: boolean }) => {
      const reqId = ++reqIdRef.current; // marca de secuencia: solo se aplica el resultado más reciente
      fetchingRef.current = true;
      if (!opts?.background) setFetching(true);
      try {
        const filtros = {
          ...buildPersonApiFilters(uiFilters),
          page: pageRef.current,
          pageSize: pageSizeRef.current,
        };
        // HU #12709 — en «Toda la red» o una hija, las rutas de red (el alcance lo decide el servidor).
        const pedir = (f: typeof filtros) =>
          networkRef.current.active
            ? tramitesClient.listNetworkIdentityPersons(f, networkRef.current.child)
            : tramitesClient.listTenantBiometricPersons(f, listTenantRef.current);
        // Las cifras de la franja salen del conjunto SIN el filtro de estado (como en Trámites): al pulsar
        // «Aprobadas» las demás no se ponen en cero. Solo hace falta una segunda consulta (de una fila) si hay estado.
        const [res, sinEstado] = await Promise.all([
          pedir(filtros),
          filtros.status ? pedir({ ...filtros, status: undefined, page: 1, pageSize: 1 }) : Promise.resolve(null),
        ]);
        if (reqId !== reqIdRef.current) return;
        setPersons(res.persons);
        setStats((sinEstado ?? res).stats);
        setTotal(res.total);
        setTotalSinEstado((sinEstado ?? res).total);
        setError(() => null);
        setLastUpdatedAt(new Date());
      } catch (err) {
        if (reqId !== reqIdRef.current) return;
        // AC7 — un 403/404 de la red no es un fallo técnico: la red no está disponible para este usuario
        // ahora (freno general, red deshecha). Se vuelve a «Mi compañía» y la pantalla recarga sola.
        if (networkRef.current.active && isScopeRejection(err)) {
          setRedNoDisponible(true);
          return;
        }
        // En auto-refresco con datos ya en pantalla, un fallo transitorio NO machaca la vista con el error.
        if (opts?.background && personsRef.current !== null) {
          return;
        }
        setError(() =>
          err instanceof Error ? err.message : 'No se pudieron cargar las validaciones.',
        );
      } finally {
        if (reqId === reqIdRef.current) {
          fetchingRef.current = false;
          setFetching(false);
          setHasLoadedOnce(true);
        }
      }
    },
    [],
  );

  // Empresas disponibles para el admin FLIT. Un fallo aquí no rompe la pantalla: el selector
  // simplemente no aparece y se sigue viendo «Todas».
  useEffect(() => {
    if (!isFlitAdmin) return;
    let vivo = true;
    void superadminClient
      .listCompanies()
      .then((res) => {
        if (vivo) setCompanies(res.data ?? []);
      })
      .catch(() => {
        if (vivo) setCompanies([]);
      });
    return () => {
      vivo = false;
    };
  }, [isFlitAdmin]);

  const companiesById = useMemo(
    () => new Map((companies ?? []).map((c) => [c.id, c])),
    [companies],
  );

  /**
   * Fija la compañía con la que salen las llamadas internas de un drawer/formulario/modal de UNA fila.
   * Solo para el admin FLIT: a un usuario de compañía el backend le impone la suya y aquí no se toca.
   */
  const openForTenant = useCallback(
    (tenantId: string | undefined) => {
      if (!isFlitAdmin) return;
      setActiveTramitesTenant(tenantId ?? (companyId || undefined));
    },
    [isFlitAdmin, companyId],
  );
  const closeTenantScope = useCallback(() => {
    if (isFlitAdmin) setActiveTramitesTenant(undefined);
  }, [isFlitAdmin]);

  // Al salir del módulo se devuelve el cliente a su tenant natural: el override es de ESTA pantalla.
  useEffect(() => () => setActiveTramitesTenant(undefined), []);

  // Eventos atascados (dead-letter): independiente de los filtros. HU #11268 — expone error/carga
  // sin romper la grilla principal (el fallo queda acotado al panel de atascadas).
  const stuckRef = useRef(stuck);
  stuckRef.current = stuck;
  const refreshStuck = useCallback(async (opts?: { background?: boolean }) => {
    if (!opts?.background) setStuckLoading(true);
    try {
      const res = await tramitesClient.listStuckIdentityValidations(listTenantRef.current);
      setStuck(res);
      setStuckError(null);
    } catch (err) {
      // En auto-refresco con datos ya mostrados, un fallo transitorio no machaca el panel.
      if (opts?.background && stuckRef.current !== null) return;
      setStuckError(
        err instanceof Error ? err.message : 'No se pudieron cargar las validaciones atascadas.',
      );
    } finally {
      if (!opts?.background) setStuckLoading(false);
    }
  }, []);

  const handleCompanyChange = (nextId: string) => {
    setCompanyId(nextId);
    // El alcance viaja por ref: se fija ANTES de recargar para que la petición salga con el nuevo.
    listTenantRef.current = isFlitAdmin ? nextId || ALL_TENANTS : undefined;
    setPersons(null);
    setStats(null);
    setHasLoadedOnce(false);
    setPage(1);
    pageRef.current = 1;
    void load(appliedRef.current);
    void refreshStuck();
  };

  // Refetch cuando cambian los filtros aplicados, la página/tamaño o el alcance de red (carga inicial
  // incluida). Espera a saber el alcance guardado de la cabeza: así no pide primero «lo propio» y luego
  // «la red» a quien ya la había elegido.
  useEffect(() => {
    if (!red.ready) return;
    void load(applied);
  }, [applied, page, pageSize, load, red.ready, networkActive, networkChild]);

  // Los eventos atascados son por-alcance (independientes de filtros/página): refrescan con los filtros.
  useEffect(() => {
    void refreshStuck();
  }, [applied, refreshStuck]);

  // Cambio externo (aprobación/rechazo en la pestaña manual, cambio de pestaña): refresca la grilla en segundo plano.
  const refreshSignalVisto = useRef(refreshSignal);
  useEffect(() => {
    if (refreshSignalVisto.current === refreshSignal) return;
    refreshSignalVisto.current = refreshSignal;
    void load(appliedRef.current, { background: true });
    void refreshStuck({ background: true });
  }, [refreshSignal, load, refreshStuck]);

  // Auto-refresco en vivo (fase 2 — "suscripción"): tras la primera carga, refresca la grilla cada
  // AUTO_REFRESH_MS con los filtros vigentes para reflejar los cambios que el backend persiste vía
  // webhook/outbox de Kyverum (aprobado/rechazado/enviado) SIN que el gestor pulse "Actualizar". Pausa
  // cuando la pestaña no está visible (ahorra red) y refresca al volver a ella; nunca solapa peticiones.
  useEffect(() => {
    if (!hasLoadedOnce) return;
    const tick = () => {
      if (typeof document !== 'undefined' && document.visibilityState !== 'visible') return;
      if (fetchingRef.current) return;
      void load(appliedRef.current, { background: true });
      void refreshStuck({ background: true });
    };
    const intervalId = setInterval(tick, AUTO_REFRESH_MS);
    const onVisibility = () => {
      if (document.visibilityState === 'visible') tick();
    };
    document.addEventListener('visibilitychange', onVisibility);
    return () => {
      clearInterval(intervalId);
      document.removeEventListener('visibilitychange', onVisibility);
    };
  }, [hasLoadedOnce, load, refreshStuck]);

  // Enlace con `?q=` (búsqueda global): llega aplicado.
  useEffect(() => {
    if (typeof window === 'undefined') return;
    const q = new URLSearchParams(window.location.search).get('q');
    if (!q?.trim()) return;
    setSearch(q);
    setAppliedSearch(q);
    setPage(1);
  }, []);

  // El buscador aplica al dejar de teclear (misma sensación que el panel anterior, sin botón «Buscar»).
  useEffect(() => {
    if (search === appliedSearch) return;
    const t = window.setTimeout(() => {
      setAppliedSearch(search);
      setPage(1);
    }, SEARCH_DEBOUNCE_MS);
    return () => window.clearTimeout(t);
  }, [search, appliedSearch]);

  /** «Aplicar» de Periodo o de «+ Filtro»: aplica el borrador completo (periodo + condiciones). */
  const handleAplicar = useCallback(() => {
    const range =
      periodo === 'Rango propio'
        ? rangoPropioDesde || rangoPropioHasta
          ? { desde: rangoPropioDesde, hasta: rangoPropioHasta }
          : null
        : rangoDePeriodo(periodo, new Date());
    setAppliedPeriodo({ label: range ? periodo : 'Sin periodo', range });
    setAppliedCondiciones(draftCondiciones);
    setPage(1);
  }, [periodo, rangoPropioDesde, rangoPropioHasta, draftCondiciones]);

  const quitarPeriodo = () => {
    setPeriodo('Sin periodo');
    setRangoPropioDesde('');
    setRangoPropioHasta('');
    setAppliedPeriodo({ label: 'Sin periodo', range: null });
    setPage(1);
  };

  const quitarCondicion = (fieldId: string) => {
    const next = appliedCondiciones.filter((c) => c.fieldId !== fieldId);
    setAppliedCondiciones(next);
    setDraftCondiciones(next);
    setPage(1);
  };

  const handleClearFilters = () => {
    setSearch('');
    setAppliedSearch('');
    setPeriodo('Sin periodo');
    setRangoPropioDesde('');
    setRangoPropioHasta('');
    setAppliedPeriodo({ label: 'Sin periodo', range: null });
    setDraftCondiciones([]);
    setAppliedCondiciones([]);
    setPage(1);
  };

  const handleEmpezarDeCero = () => {
    setDraftCondiciones([]);
    setAppliedCondiciones([]);
    setPage(1);
  };

  const handleRefresh = async () => {
    await load(appliedRef.current);
    void refreshStuck();
  };

  const handlePageChange = useCallback((p: number) => setPage(Math.max(1, p)), []);
  const handlePageSizeChange = useCallback((size: number) => {
    recordarPageSize(size);
    setPage(1); // cambiar el tamaño reinicia a la primera página
  }, []);

  // Reencolar ("desatascar") un evento: con la compañía DEL EVENTO (en «Todas» cada fila es de una).
  const handleRequeue = useCallback(
    async (event: StuckIdentityValidation) => {
      const id = event.id;
      setRequeuing((s) => new Set(s).add(id));
      try {
        await tramitesClient.requeueStuckIdentityValidation(
          id,
          isFlitAdmin ? (event.tenantId ?? (companyId || undefined)) : undefined,
        );
        // El worker lo retomará; ya no figura como atascado. Refresca ambas vistas.
        await Promise.all([refreshStuck(), load(appliedRef.current, { background: true })]);
      } catch {
        void refreshStuck(); // refleja el estado real si el reencolado falló
      } finally {
        setRequeuing((s) => {
          const next = new Set(s);
          next.delete(id);
          return next;
        });
      }
    },
    [refreshStuck, load, isFlitAdmin, companyId],
  );

  // Reencolar TODOS los atascados de una vez: solo con UNA compañía (la ruta es por compañía).
  const handleRequeueAll = useCallback(async () => {
    setRequeuingAll(true);
    try {
      await tramitesClient.requeueAllStuckIdentityValidations(isFlitAdmin ? companyId || undefined : undefined);
      await Promise.all([refreshStuck(), load(appliedRef.current, { background: true })]);
    } catch {
      void refreshStuck();
    } finally {
      setRequeuingAll(false);
    }
  }, [refreshStuck, load, isFlitAdmin, companyId]);

  // ── Gestión de prevalidaciones (crear / editar / reenviar) ────────────────────

  const bumpResendMeta = useCallback((id: string) => {
    setResendMeta((prev) => {
      const cur = prev[id] ?? { count: 0, cooldownUntil: null };
      return { ...prev, [id]: { count: cur.count + 1, cooldownUntil: Date.now() + 5 * 60_000 } };
    });
  }, []);

  const applyRateLimit = useCallback((id: string, info: RateLimitInfo) => {
    setResendMeta((prev) => {
      const cur = prev[id] ?? { count: 0, cooldownUntil: null };
      return {
        ...prev,
        [id]: {
          count: info.maxedOut ? MAX_REENVIOS : cur.count,
          cooldownUntil: info.cooldownMinutes
            ? Date.now() + info.cooldownMinutes * 60_000
            : cur.cooldownUntil,
        },
      };
    });
  }, []);

  const closeForm = () => {
    setShowForm(false);
    setPrefillNueva(undefined);
    closeTenantScope();
  };

  const handleCreated = (result: IniciarPrevalidacionResult) => {
    closeForm();
    setSuccessResult(result);
    void load(appliedRef.current);
  };

  /**
   * El documento ya tenía validación en vuelo: no se creó fila nueva. El formulario ya actualizó el
   * correo (si venía distinto) y reenvió el enlace; aquí solo se refleja el resultado y se refresca.
   */
  /** Rondas de envío (según el servidor) de una validación: las de la fila si las trae, o las de su persona en la lista. */
  const rondasDe = (validationId: string, row?: TenantBiometricValidation) =>
    (row ? rondasDeFila(row) : null) ??
    rondasDeFila(persons?.find((p) => p.latestValidationId === validationId) ?? {});

  /**
   * Rondas tras un reenvío: UNA más que las de la columna Rondas. Solo si el servidor no las informa se cae al
   * conteo de esta sesión (que empieza en 0 al recargar).
   */
  const intentosTrasReenvio = (validationId: string, row?: TenantBiometricValidation) => {
    const r = rondasDe(validationId, row);
    return r
      ? { usados: Math.min(r.usadas + 1, r.max), max: r.max }
      : { usados: (resendMeta[validationId]?.count ?? 0) + 1, max: MAX_REENVIOS };
  };

  const handleReused = (info: PrevalidacionReuseInfo) => {
    closeForm();
    bumpResendMeta(info.validationId);
    const intentos = intentosTrasReenvio(info.validationId);
    const notice =
      info.kind === 'email_actualizado'
        ? `Ya existía una validación para este documento en este tenant: no se creó una nueva. Se actualizó el correo a ${info.email} y se reenvió el enlace.`
        : `Ya existía una validación para este documento en este tenant con ese mismo correo: no se creó una nueva ni se modificó nada, solo se reenvió el enlace.`;
    setResendResult({
      email: info.email,
      queued: info.queued,
      ...intentos,
      enlaceManualEnviado: info.enlaceManualEnviado,
      notice,
    });
    setLiveMessage(notice);
    void load(appliedRef.current);
  };

  /** Abre el formulario de nueva prevalidación en la compañía indicada (o la natural del usuario). */
  const openNewForm = (tenantId: string | undefined, prefill?: PrefillNueva) => {
    openForTenant(tenantId);
    setPrefillNueva(prefill);
    setShowForm(true);
  };

  const handleNew = () => {
    // AC4 — crear es solo en lo propio: con la red o una hija elegida el botón está deshabilitado.
    if (networkActive) return;
    setSuccessResult(null);
    // AC7 — en «Todas» no hay compañía que suponer: se pide antes de abrir el formulario.
    if (viendoTodas) {
      setPickingCompanyForNew(true);
      return;
    }
    openNewForm(undefined);
  };

  /** HU #10944 (D9/borde) — "Nueva prevalidación" para la misma persona desde un registro aprobado. */
  const handleNewFor = (row: TenantBiometricValidation) => {
    openNewForm(row.tenantId, {
      documentType: row.documentType,
      documentNumber: row.documentNumber,
      name: row.name,
      // Bug #15224 — el correo que ya tiene la persona; se puede cambiar antes de crear.
      email: row.email ?? undefined,
    });
  };

  // Bug #15224 — tras un reenvío, el detalle abierto se recarga solo (antes había que pulsar «Actualizar estado»).
  const [recargaDetalle, setRecargaDetalle] = useState(0);
  const recargarDetalle = () => setRecargaDetalle((n) => n + 1);

  const handleEditSaved = (row: TenantBiometricValidation, result: EditarPrevalidacionResult) => {
    setEditingRow(null);
    // Con el detalle abierto, la compañía de la persona sigue activa: se suelta al cerrar el detalle.
    if (!personDetail) closeTenantScope();
    if (result.resent) {
      // El flujo manual no tiene rondas ni reenvíos del proveedor: solo se informa el correo.
      const manual = row.provider === 'manual';
      if (!manual) bumpResendMeta(row.id);
      setResendResult({
        email: result.validation.email,
        ...(manual ? {} : intentosTrasReenvio(row.id, row)),
        enlaceManualEnviado: result.enlaceManualEnviado,
      });
      setLiveMessage(
        result.enlaceManualEnviado === false
          ? `Datos actualizados, pero el correo con el enlace nuevo no salió a ${result.validation.email}.`
          : `Datos actualizados. Validación reenviada a ${result.validation.email}.`,
      );
    } else {
      setLiveMessage('Datos de la validación actualizados. No hubo cambio de correo, no se reenvió.');
    }
    void load(appliedRef.current);
    recargarDetalle();
  };

  /** Compañía con la que sale una acción directa sobre la fila (solo el admin FLIT la envía). */
  const rowTenant = (row: TenantBiometricValidation) =>
    isFlitAdmin ? (row.tenantId ?? (companyId || undefined)) : undefined;

  /** Reenvío de una prevalidación standalone: mismo registro, enlace nuevo. */
  const confirmarReenvio = async (row: TenantBiometricValidation) => {
    // Bug #15279 — una aprobada no se reenvía por id: si venció y no es de un trámite, se crea la nueva
    // con los mismos datos, sin volver a llenar el formulario.
    if (row.status === 'aprobado') {
      const creada = await tramitesClient.createPrevalidacion(
        {
          documentType: row.documentType,
          documentNumber: row.documentNumber,
          name: row.name,
          email: row.email ?? '',
        },
        rowTenant(row),
      );
      const destino = row.email ?? '';
      setResendResult({ email: destino, queued: creada.enqueued });
      setLiveMessage(`Validación reenviada a ${destino}.`);
      return;
    }
    const result = await tramitesClient.resendPrevalidacion(row.id, rowTenant(row));
    const intentos = intentosTrasReenvio(row.id, row);
    bumpResendMeta(row.id);
    setResendResult({
      email: result.validation.email,
      queued: result.queued,
      ...(row.provider === 'manual' || row.esMandatario ? {} : intentos),
      enlaceManualEnviado: result.enlaceManualEnviado,
    });
    setLiveMessage(
      result.enlaceManualEnviado === false
        ? `El correo con el enlace nuevo no salió a ${result.validation.email}.`
        : result.queued
        ? `La validación quedó encolada para reenviarse a ${result.validation.email}.`
        : `Validación reenviada a ${result.validation.email}.`,
    );
  };

  /**
   * Reintento de una validación de trámite que terminó mal (rechazada, vencida o con el envío
   * agotado): lanza una validación NUEVA para esa parte por el mismo endpoint que usa el wizard, en
   * vez de reenviar la vieja (el backend prohíbe tocar por id una validación de trámite — D12).
   * El trámite debe admitir cambios (borrador o subsanación); si no, el backend responde 409 y el
   * mensaje explica que hay que abrir una subsanación.
   */
  const confirmarReintento = async (row: TenantBiometricValidation) => {
    if (!row.instanceId || !row.partyRole) throw new Error('La fila no identifica el trámite ni la parte.');
    const parte = row.partyRole as BiometricParte;
    if (row.provider === 'mock') {
      await tramitesClient.simulateBiometric(row.instanceId, { parte }, rowTenant(row));
    } else {
      await tramitesClient.iniciarBiometric(row.instanceId, { parte }, rowTenant(row));
    }
    setLiveMessage(
      `Se lanzó una validación de identidad nueva para ${row.name} en el trámite ${row.referenceNumber ?? ''}.`.trim(),
    );
  };

  const handleConfirmAction = async () => {
    if (!confirmAction) return;
    const { row, mode } = confirmAction;
    setResendSubmitting(true);
    setResendConfirmError(null);
    try {
      if (mode === 'retry') await confirmarReintento(row);
      else await confirmarReenvio(row);
      setConfirmAction(null);
      void load(appliedRef.current);
      recargarDetalle();
    } catch (err) {
      if (err instanceof TramitesApiError) {
        // 409 del trámite: el gate real es de negocio (radicado ⇒ congelado), no un fallo técnico.
        setResendConfirmError(
          mode === 'retry' && err.status === 409
            ? `${err.message} Si el trámite ya fue radicado, abre una subsanación para poder revalidar la identidad.`
            : err.message,
        );
        if (err.status === 429) applyRateLimit(row.id, parseRateLimitDetail(err.message));
      } else {
        setResendConfirmError(
          err instanceof Error ? err.message : 'No se pudo enviar la validación.',
        );
      }
    } finally {
      setResendSubmitting(false);
    }
  };

  // HU #12164 (AC1) — reenvío administrativo de una validación de trámite, mismo endpoint/modal que
  // el Dashboard (HU #12161/#12163): éxito recarga la grilla (el estado/reenvíos cambiaron) y avisa
  // por toast, igual que `AdminTramiteAcciones`.
  const handleAdminReenviarSuccess = (message: string) => {
    showToast(message, 'success');
    void load(appliedRef.current);
    recargarDetalle();
  };
  const handleAdminReenviarError = (message: string) => {
    showToast(message, 'error');
  };

  /**
   * «Reenviar» desde el detalle de la persona: hace EXACTAMENTE lo mismo que «Reenviar» del menú de Acciones de la
   * lista (mismo modal, mismo endpoint, mismas reglas — `modoReenvio`). El detalle trae `BiometricValidation`; se
   * arma la fila equivalente de la lista para reutilizar esos mismos manejadores.
   */
  const filaDesdeDetalle = (v: BiometricValidation): TenantBiometricValidation => ({
    id: v.id,
    tenantId: personDetail?.tenantId,
    instanceId: v.procedureInstanceId ?? null,
    referenceNumber: v.referenceNumber ?? null,
    modalidad: v.modalidad ?? null,
    partyRole: v.partyRole,
    esMandatario: personDetail?.mandatario,
    name: v.name,
    documentType: v.documentType,
    documentNumber: v.documentNumber,
    status: v.status,
    score: v.score,
    provider: v.provider,
    expired: v.expired,
    rejectionReasonCode: v.rejectionReasonCode ?? null,
    createdAt: v.createdAt ?? '',
    validatedAt: v.validatedAt,
    validUntil: null,
    daysRemaining: null,
    captureUrl: v.captureUrl,
    linkExpiresAt: v.expiresAt,
    email: v.email,
    puedeRevalidar: v.puedeRevalidar,
  });
  const reenviarDesdeDetalle = (v: BiometricValidation) => {
    const row = filaDesdeDetalle(v);
    // Bug #15279 — identidad vencida con el trámite sin firma: reenvío del trámite, lo decide quien gestiona.
    if (v.puedeRevalidar && row.instanceId && puedeReenviarValidacionAdmin) {
      setAdminReenviarRow(row);
      return;
    }
    if (identidadVencidaSinTramite(v)) {
      setResendConfirmError(null);
      setConfirmAction({ row, mode: 'resend' });
      return;
    }
    const modo = modoReenvio(
      { status: row.status, expired: row.expired, esTramite: row.instanceId !== null },
      puedeReenviarValidacionAdmin,
    );
    if (modo === 'admin') setAdminReenviarRow(row);
    else if (modo) {
      setResendConfirmError(null);
      setConfirmAction({ row, mode: modo === 'retry' ? 'retry' : 'resend' });
    }
  };

  // AC8 — estados de UI. La carga inicial (skeleton) solo aplica antes de la primera respuesta.
  const initialLoading = !hasLoadedOnce && persons === null && error === null;
  const isEmpty = persons !== null && persons.length === 0;
  // "Sin resultados" (AC2) vs "Aún no hay validaciones" se decide por los filtros EFECTIVAMENTE aplicados.
  const filtersActive = hasActiveValidacionesFilters(applied);
  // Compañía concreta que está mirando el admin FLIT (undefined = «Todas»).
  const empresaVista = isFlitAdmin && companyId !== '' ? companiesById.get(companyId) : undefined;
  const companyLabel = (tenantId: string | undefined, tenantName: string | null | undefined) => {
    const c = tenantId ? companiesById.get(tenantId) : undefined;
    return { nombre: c?.razonSocial ?? tenantName ?? '—', nit: c?.nit ?? null };
  };

  // HU #12709 — selector de alcance de la cabeza de red (mismo componente que Trámites).
  const networkSelector = red.isGroupParent ? (
    <div className="flex shrink-0 items-center gap-2">
      <NetworkScopeSelector
        scope={redNoDisponible ? { mode: 'own' } : red.scope}
        onChange={(next) => {
          setRedNoDisponible(false);
          red.setScope(next);
          setPage(1);
        }}
        hijos={red.children}
        childrenStatus={red.childrenStatus}
        disabled={red.saving}
        testId="identidad-network-scope-select"
      />
      {networkActive ? <NetworkScopeBadge scope={red.scope} hijos={red.children} testId="identidad-network-scope-badge" /> : null}
    </div>
  ) : null;

  const companySelector =
    isFlitAdmin && companies !== null && companies.length > 0 ? (
      <div className="w-64 max-w-full shrink-0">
        <SearchableSelect
          id="identidad-compania"
          label="Compañía"
          hideLabel
          options={companies.map((c) => ({ value: c.id, label: c.razonSocial, hint: c.nit }))}
          value={companyId}
          onChange={handleCompanyChange}
          defaultLabel="Todas las compañías"
          placeholder="Buscar compañía…"
        />
      </div>
    ) : null;

  return (
    <div className="app-bg px-4 lg:px-6 pt-6 pb-10 flex flex-col gap-4 text-foreground">
      {/* Anuncios para lector de pantalla del resultado de crear/editar/reenviar (WCAG 2.1 AA) */}
      <div className="sr-only" role="status" aria-live="polite">
        {liveMessage}
      </div>

      <ModuleTitle
        title={IDENTIDAD_MODULE_TITLE}
        subtitle="Monitoreo, verificación biométrica y gestión de estados de identidad en tiempo real."
        right={
          <div className="flex items-center gap-2">
            {hasLoadedOnce ? <LiveIndicator at={lastUpdatedAt} /> : null}
            <CampanaIncidencias
              tenantId={listTenantRef.current}
              atascadas={stuck?.total ?? 0}
              cargando={stuckLoading}
              actualizado={lastUpdatedAt}
              onClick={() => setIncidenciasOpen(true)}
            />
          </div>
        }
      />

      {(renderTabs ?? ((c: ReactNode) => c))(<>
      {stuckLoading ? (
        <div className="sr-only" role="status" aria-label="Cargando validaciones atascadas">
          Cargando validaciones atascadas
        </div>
      ) : null}

      <div className="relative flex flex-col items-stretch gap-4 sm:flex-row">
        <div className="min-w-0 flex-1">
          <FranjaIdentidad
            stats={stats}
            totalPersonas={totalSinEstado}
            loading={initialLoading}
            estadoAplicado={appliedCondiciones.find((c) => c.fieldId === 'status')?.values[0] ?? ''}
            onElegir={(estado) => {
              const sinEstado = appliedCondiciones.filter((c) => c.fieldId !== 'status');
              const next: IdentityFilterCondition[] = estado
                ? [...sinEstado, { fieldId: 'status', values: [estado] }]
                : sinEstado;
              setAppliedCondiciones(next);
              setDraftCondiciones(next);
              setPage(1);
            }}
          />
        </div>
        <button
          type="button"
          onClick={handleNew}
          disabled={networkActive}
          aria-label="Crear nueva prevalidación de identidad"
          aria-describedby={networkActive ? 'val-nueva-solo-propio' : undefined}
          title={networkActive ? 'Disponible en Mi compañía' : undefined}
          className="flex h-[88px] w-full shrink-0 flex-col items-center justify-center rounded-2xl px-4 text-[13px] font-semibold leading-tight text-white transition hover:opacity-90 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand disabled:cursor-not-allowed disabled:opacity-50 sm:w-36"
          style={{ background: 'var(--di-gradient-action)' }}
        >
          <span>Nueva</span>
          <span>prevalidación</span>
          {networkActive ? (
            <span id="val-nueva-solo-propio" className="mt-1 text-[10px] font-medium opacity-90">
              Disponible en Mi compañía
            </span>
          ) : null}
        </button>
      </div>

      <div>
        <ValidacionesFiltrosBar
          scopeSelector={companySelector ?? networkSelector}
          search={search}
          onSearchChange={setSearch}
          periodo={periodo}
          onPeriodoChange={setPeriodo}
          rangoPropioDesde={rangoPropioDesde}
          rangoPropioHasta={rangoPropioHasta}
          onRangoPropioDesdeChange={setRangoPropioDesde}
          onRangoPropioHastaChange={setRangoPropioHasta}
          draftCondiciones={draftCondiciones}
          onDraftCondicionesChange={setDraftCondiciones}
          condicionesAplicadasCount={appliedCondiciones.length}
          onAplicar={handleAplicar}
          onEmpezarDeCero={handleEmpezarDeCero}
          columnSelector={
            <ColumnSelector
              columns={IDENTIDAD_COLUMNS.map(({ key, label }) => ({ key, label }))}
              visible={visibleColumns}
              onChange={setVisibleColumns}
              order={columnOrder}
              onReorder={setColumnOrder}
              onReset={resetColumns}
              disabled={savingColumns}
              buttonClassName={controlCls(visibleColumns.length < IDENTIDAD_COLUMN_KEYS.length)}
            />
          }
        />
        <FiltrosChipsTira
          periodo={appliedPeriodo.label}
          onQuitarPeriodo={quitarPeriodo}
          chips={appliedCondiciones.map((c) => ({ key: c.fieldId, label: describeIdentityFilter(c) }))}
          onQuitarChip={quitarCondicion}
          onLimpiarTodo={filtersActive ? handleClearFilters : undefined}
        />
        {empresaVista ? (
          // Salvaguarda que ya tenía el panel anterior: mirando UNA compañía ajena, lo que se haga
          // desde aquí la afecta a ella. En «Todas» cada fila lleva su compañía en la columna.
          <p className="mt-2 text-xs" style={{ color: 'var(--color-flit-brand)' }} role="status" aria-live="polite">
            Estás viendo los datos de <strong>{empresaVista.razonSocial}</strong>. Todo lo que hagas desde
            esta pantalla afecta a esa empresa.
          </p>
        ) : null}
        <p className="sr-only" role="status" aria-live="polite">
          {fetching ? 'Buscando…' : total === 0 ? 'Sin resultados' : `${total} persona${total === 1 ? '' : 's'}`}
        </p>
      </div>

      {incidenciasOpen ? (
        <StuckIncidenciasDialog
          stuck={stuck}
          stuckLoading={stuckLoading}
          stuckError={stuckError}
          requeuing={requeuing}
          requeuingAll={requeuingAll}
          onRequeue={handleRequeue}
          onRequeueAll={() => void handleRequeueAll()}
          requeueAllDisabledReason={
            viendoTodas ? 'Elige una compañía para reintentar todas sus incidencias.' : null
          }
          showCompany={viendoTodas}
          companyName={(e) => companyLabel(e.tenantId, e.tenantName).nombre}
          onRetryLoad={() => void refreshStuck()}
          onClose={() => setIncidenciasOpen(false)}
          novedades={(atascadas) => (
            <NovedadesValidaciones
              atascadas={atascadas}
              tenantId={listTenantRef.current}
              companyName={viendoTodas ? (p) => companyLabel(p.tenantId, p.tenantName).nombre : undefined}
              onVer={(p) => {
                setIncidenciasOpen(false);
                openForTenant(p.tenantId);
                setPersonDetail({
                  documentType: p.documentType,
                  documentNumber: p.documentNumber,
                  tenantId: p.tenantId,
                  soloConsulta: esSoloConsulta(p.tenantId),
                  mandatario: Boolean(p.esMandatario),
                });
              }}
            />
          )}
        />
      ) : null}

      {error && (
        <div
          className="rounded-2xl p-4 border text-xs flex items-start gap-3"
          style={{ borderColor: 'var(--badge-danger-border)', background: 'var(--badge-danger-bg)', color: 'var(--badge-danger-fg)' }}
          role="alert"
          aria-live="polite"
        >
          <IconoAviso tipo="error" className="h-4 w-4 shrink-0 mt-0.5" />
          <div className="space-y-2">
            <p className="font-semibold">No se pudieron cargar las validaciones.</p>
            <p className="opacity-80">{error}</p>
            <button
              type="button"
              onClick={() => void handleRefresh()}
              className="px-3 py-1.5 rounded-lg text-[11px] font-semibold bg-destructive text-destructive-foreground focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
            >
              Reintentar
            </button>
          </div>
        </div>
      )}

      {/* Bug #13055 — carga con el loader del carrito (antes, esqueleto animate-pulse). */}
      {initialLoading && <CarLoaderModal label="Cargando validaciones de identidad…" />}

      {isEmpty && (
        <div
          className="flex-1 min-h-0 grid place-items-center rounded-2xl border"
        >
          <div className="text-center max-w-md px-6 py-10">
            <Icono nombre="biometria" className="mx-auto h-10 w-10 opacity-30" />
            {filtersActive ? (
              // AC2 — hubo respuesta vacía CON filtros activos: no es el estado inicial sin datos.
              <>
                <p className="mt-3 text-sm font-semibold">Sin resultados.</p>
                <p className="mt-1 text-xs opacity-70">
                  Ninguna validación coincide con los filtros aplicados. Ajusta o limpia los filtros
                  para ver más resultados.
                </p>
              </>
            ) : (
              <>
                <p className="mt-3 text-sm font-semibold">Aún no hay validaciones de identidad.</p>
                <p className="mt-1 text-xs opacity-70">
                  Aparecen aquí cuando inicias la identidad de una parte desde el paso de identidad de
                  un trámite, o cuando creas una prevalidación desde esta pantalla.
                </p>
                <button
                  type="button"
                  onClick={handleNew}
                  className="mt-4 mx-auto flex items-center gap-2 rounded-xl px-4 py-2 text-sm font-semibold text-white focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-flit-brand"
                  style={{ background: 'var(--gradient-action)' }}
                >
                  Nueva prevalidación
                </button>
              </>
            )}
          </div>
        </div>
      )}

      {!initialLoading && !isEmpty && persons !== null && (
        <div className={`flex flex-col ${TABLA_TARJETA_CLS}`}>
          <PersonasTable
            rows={persons}
            columns={tableColumns}
            columnWidths={columnWidths}
            esSoloConsulta={esSoloConsulta}
            companyLabel={companyLabel}
            now={nowTick}
            resendMeta={resendMeta}
            onOpenPerson={(docType, docNumber, tenantId, mandatario) => {
              openForTenant(tenantId);
              setPersonDetail({
                documentType: docType,
                documentNumber: docNumber,
                tenantId,
                soloConsulta: esSoloConsulta(tenantId),
                mandatario,
              });
            }}
            onEdit={(row) => {
              openForTenant(row.tenantId);
              if (row.instanceId) setDatosTramiteRow(row);
              else setEditingRow(row);
            }}
            onResendClick={(row) => {
              setResendConfirmError(null);
              setConfirmAction({ row, mode: 'resend' });
            }}
            onRetryClick={(row) => {
              setResendConfirmError(null);
              setConfirmAction({ row, mode: 'retry' });
            }}
            onNewFor={handleNewFor}
            canAdminReenviar={puedeReenviarValidacionAdmin}
            canReenviarMandatario={puedeReenviarMandatario}
            onAdminReenviarClick={(row) => {
              openForTenant(row.tenantId);
              setAdminReenviarRow(row);
            }}
            canVencer={isFlitAdmin}
            onVencerClick={(row) => setVencerRow(row)}
          />

          {/* HU #12707 (AC9) — pie de Trámites: «Filas por página» + navegación numerada. Bug #13055:
              ahora con la `Pagination` estándar (el tamaño se sigue recordando en la sesión). */}
          <Pagination
            page={page}
            pageSize={pageSize}
            totalCount={total}
            onPageChange={handlePageChange}
            onPageSizeChange={handlePageSizeChange}
            noun="validaciones"
            ariaLabel="Paginación de validaciones"
          />
        </div>
      )}

      {/* Detalle de la persona: desglose por validación + bitácoras de envío/reenvío/aprobación/rechazo. */}
      {personDetail && (
        <PersonIdentityDetailDrawer
          documentType={personDetail.documentType}
          documentNumber={personDetail.documentNumber}
          networkTenantId={personDetail.soloConsulta ? personDetail.tenantId : undefined}
          mandatario={personDetail.mandatario}
          canManage={puedeGestionarModulo}
          reenvio={
            puedeGestionarModulo
              ? {
                  canAdminReenviar: puedeReenviarValidacionAdmin,
                  motivoBloqueo: (v) => motivoReenvioBloqueado(resendMeta[v.id], nowTick, rondasDe(v.id)),
                  onReenviar: reenviarDesdeDetalle,
                }
              : undefined
          }
          tenantId={personDetail.tenantId}
          recargaTick={recargaDetalle}
          onEditar={(v) => {
            openForTenant(personDetail.tenantId);
            setEditingRow(filaDesdeDetalle(v));
          }}
          onClose={() => {
            // Escape con el formulario de edición encima no debe cerrar el detalle ni soltar la compañía.
            if (editingRow) return;
            setPersonDetail(null);
            closeTenantScope();
          }}
          onStatusChanged={() => {
            void load(appliedRef.current, { background: true });
            onListChanged?.();
          }}
          onVerEnManuales={
            isFlitAdmin
              ? (id) => {
                  // Cierra el detalle y navega por enlace profundo: Validaciones activa la pestaña y abre el detalle.
                  setPersonDetail(null);
                  closeTenantScope();
                  window.history.pushState(null, '', enlaceDetalleManual(id));
                }
              : undefined
          }
        />
      )}

      {/* AC7 — «Nueva prevalidación» en «Todas»: primero la compañía. */}
      {pickingCompanyForNew && companies && (
        <CompanyPickerDialog
          companies={companies}
          onCancel={() => setPickingCompanyForNew(false)}
          onPick={(tenantId) => {
            setPickingCompanyForNew(false);
            openNewForm(tenantId);
          }}
        />
      )}

      {/* Modal: creación (también "Nueva prevalidación" precargada para revalidar, D9/borde) */}
      {showForm && (
        <PrevalidacionForm
          onClose={closeForm}
          onSuccess={handleCreated}
          onReused={handleReused}
          initialValues={prefillNueva}
        />
      )}

      {successResult && (
        <PrevalidacionSuccessPanel
          result={successResult}
          onClose={() => setSuccessResult(null)}
          onNew={handleNew}
        />
      )}

      {/* Modal: edición (HU #10944, AC1/AC3/AC4/AC6) */}
      {editingRow && (
        <PrevalidacionEditForm
          row={editingRow}
          onClose={() => {
            setEditingRow(null);
            if (!personDetail) closeTenantScope();
          }}
          onSaved={(result) => handleEditSaved(editingRow, result)}
          onRateLimited={(info) => applyRateLimit(editingRow.id, info)}
        />
      )}

      {datosTramiteRow && (
        <DatosDesdeTramiteDialog
          row={datosTramiteRow}
          onClose={() => {
            setDatosTramiteRow(null);
            closeTenantScope();
          }}
        />
      )}

      {/* Confirmación de envío (HU #10944, AC2): reenvío standalone o reintento de trámite */}
      {confirmAction && (
        <div
          className={`fixed inset-0 z-50 flex items-center justify-center px-4 ${MODAL_VELO_CLS}`}
          role="alertdialog"
          aria-modal="true"
          aria-labelledby="val-resend-confirm-title"
        >
          <div className={`${DIALOGO_PANEL} w-full max-w-sm`}>
            <div className={MODAL_CABECERA_CLS}>
              <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
              <Icono nombre="radicacion" disco size={52} />
              <h2 id="val-resend-confirm-title" className={MODAL_TITULO_CLS}>
                Reenviar validación
              </h2>
            </div>
            <div className="p-6">
            <p className="text-sm opacity-70">
              {confirmAction.mode === 'retry' ? (
                <>
                  Se lanzará una validación de identidad <strong>nueva</strong> para{' '}
                  <strong>{confirmAction.row.name}</strong> en el trámite{' '}
                  <strong>{confirmAction.row.referenceNumber ?? '—'}</strong>, con el correo registrado
                  en el trámite. La anterior queda en el historial.
                </>
              ) : confirmAction.row.status === 'aprobado' ? (
                <>
                  La identidad de <strong>{confirmAction.row.name}</strong> venció. Se enviará un enlace
                  nuevo a <strong>{confirmAction.row.email ?? 'el correo registrado'}</strong>.
                </>
              ) : (
                <>
                  ¿Reenviar el enlace de validación de <strong>{confirmAction.row.name}</strong>? El
                  enlace anterior dejará de funcionar.
                </>
              )}
            </p>
            {resendConfirmError && (
              <p role="alert" aria-live="assertive" className="mt-2 text-xs font-medium text-destructive">
                {resendConfirmError}
              </p>
            )}
            <div className="mt-4 flex justify-end gap-3">
              <button
                type="button"
                onClick={() => {
                  setConfirmAction(null);
                  setResendConfirmError(null);
                }}
                disabled={resendSubmitting}
                className={buttonClass({ variant: 'secondary', size: 'sm' })}
              >
                Cancelar
              </button>
              <button
                type="button"
                onClick={() => void handleConfirmAction()}
                disabled={resendSubmitting}
                className={buttonClass({ size: 'sm' })}
              >
                {resendSubmitting ? 'Enviando…' : 'Confirmar reenvío'}
              </button>
            </div>
            </div>
          </div>
        </div>
      )}

      {/* Resultado del reenvío (manual, al editar el correo, o por documento ya existente) */}
      {resendResult && (
        <PrevalidacionResendResultPanel
          email={resendResult.email}
          queued={resendResult.queued}
          usados={resendResult.usados}
          max={resendResult.max}
          enlaceManualEnviado={resendResult.enlaceManualEnviado}
          notice={resendResult.notice}
          onClose={() => setResendResult(null)}
        />
      )}

      {/* HU #12164 (AC1) — reenvío administrativo de una validación DE TRÁMITE: mismo modal y mismo
          endpoint (HU #12161) que "Reenviar validación" del menú de Acciones del Dashboard de
          Trámites. `instanceId` siempre existe aquí: solo se abre desde filas con trámite (ver
          `ValidacionRow`). */}
      {adminReenviarRow && adminReenviarRow.instanceId && (
        <ReenviarValidacionIdentidadModal
          open
          onClose={() => {
            setAdminReenviarRow(null);
            closeTenantScope();
          }}
          instanceId={adminReenviarRow.instanceId}
          referenceNumber={adminReenviarRow.referenceNumber ?? ''}
          initialValidationId={adminReenviarRow.id}
          initialPersona={{ partyRole: adminReenviarRow.partyRole, name: adminReenviarRow.name }}
          onSuccess={handleAdminReenviarSuccess}
          onError={handleAdminReenviarError}
        />
      )}
      </>)}
      {vencerRow && (
        <VencerIdentidadModal
          row={vencerRow}
          onClose={() => setVencerRow(null)}
          onVencida={() => void load(appliedRef.current, { background: true })}
        />
      )}
    </div>
  );
}

/**
 * HU #12707 (AC7) — elegir la compañía antes de crear una prevalidación cuando el admin FLIT está en
 * «Todas»: una prevalidación es siempre de UNA compañía y no hay ninguna que suponer.
 */
function CompanyPickerDialog({
  companies,
  onCancel,
  onPick,
}: {
  companies: CompanyItem[];
  onCancel: () => void;
  onPick: (tenantId: string) => void;
}) {
  const [elegida, setElegida] = useState('');
  useBloqueoScroll(true);
  return (
    <div
      className={`fixed inset-0 z-50 flex items-center justify-center px-4 ${MODAL_VELO_CLS}`}
      role="dialog"
      aria-modal="true"
      aria-labelledby="val-pick-company-title"
    >
      {/* El buscador pinta la lista por fuera del cuadro. El recorte del panel la dejaba en una
          franja ilegible; este diálogo deja salir el menú. */}
      <div className={`${DIALOGO_PANEL} w-full max-w-md !overflow-visible`}>
        <div className={MODAL_CABECERA_CLS}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <Icono nombre="empresas" disco size={52} />
          <h2 id="val-pick-company-title" className={MODAL_TITULO_CLS}>
            ¿Para qué compañía es la prevalidación?
          </h2>
        </div>
        <div className="p-6">
        <p className="text-sm opacity-70">
          Estás viendo todas las compañías. La prevalidación queda registrada en la que elijas.
        </p>
        <div className="mt-4">
          <SearchableSelect
            id="identidad-nueva-compania"
            label="Compañía"
            options={companies.map((c) => ({ value: c.id, label: c.razonSocial, hint: c.nit }))}
            value={elegida}
            onChange={setElegida}
            placeholder="Buscar compañía…"
          />
        </div>
        <div className="mt-5 flex justify-end gap-3">
          <button
            type="button"
            onClick={onCancel}
            className={buttonClass({ variant: 'secondary', size: 'sm' })}
          >
            Cancelar
          </button>
          <button
            type="button"
            onClick={() => onPick(elegida)}
            disabled={elegida === ''}
            className={buttonClass({ size: 'sm' })}
          >
            Continuar
          </button>
        </div>
        </div>
      </div>
    </div>
  );
}

/**
 * Indicador de auto-refresco "En vivo" + hora de la última actualización. Decorativo: NO usa aria-live
 * (evita anunciar la hora cada 15 s a lectores de pantalla); los cambios de datos relevantes se anuncian
 * vía el contador role="status" del toolbar. El título da el contexto en hover/foco.
 */
function LiveIndicator({ at }: { at: Date | null }) {
  const time = at
    ? at.toLocaleTimeString('es-CO', { timeZone: ZONA_COLOMBIA, hour: '2-digit', minute: '2-digit', second: '2-digit' })
    : null;
  return (
    <span
      {...etiquetaKit('success', { className: 'shrink-0' })}
      title={time ? `La lista se actualiza automáticamente · ${time}` : 'La lista se actualiza automáticamente'}
    >
      <span className="relative flex h-2 w-2" aria-hidden="true">
        <span
          className="absolute inline-flex h-full w-full animate-ping rounded-full opacity-60"
          style={{ background: 'var(--flit-success-ink)' }}
        />
        <span className="relative inline-flex h-2 w-2 rounded-full" style={{ background: 'var(--flit-success-ink)' }} />
      </span>
      En vivo
    </span>
  );
}

/**
 * Clave de agrupación por persona (HU #11268). Documento normalizado (trim+upper); si no hay
 * documento ni nombre utilizable → grupo de no identificados.
 */
export function stuckPersonGroupKey(event: StuckIdentityValidation): string {
  const tipo = (event.documentType ?? '').trim().toUpperCase();
  const numero = (event.documentNumber ?? '').trim().toUpperCase();
  // HU #12707 — la persona es compañía + documento: en «Todas» la misma cédula de dos compañías son
  // dos grupos. Con una sola compañía el prefijo es el mismo para todos y el agrupado no cambia.
  if (tipo || numero) return `${event.tenantId ?? ''}|${tipo}|${numero}`;
  return '__unidentified__';
}

export type StuckPersonGroup = {
  key: string;
  label: string;
  events: StuckIdentityValidation[];
};

/** Agrupa eventos atascados por persona; no identificados al final. */
export function groupStuckByPerson(events: StuckIdentityValidation[]): StuckPersonGroup[] {
  const map = new Map<string, StuckPersonGroup>();
  for (const event of events) {
    const key = stuckPersonGroupKey(event);
    let group = map.get(key);
    if (!group) {
      const isUnidentified = key === '__unidentified__';
      const label = isUnidentified
        ? 'No identificados'
        : (event.name?.trim() ||
          [event.documentType, event.documentNumber].filter(Boolean).join(' ') ||
          'Persona');
      group = { key, label, events: [] };
      map.set(key, group);
    }
    group.events.push(event);
  }
  const groups = [...map.values()];
  groups.sort((a, b) => {
    if (a.key === '__unidentified__') return 1;
    if (b.key === '__unidentified__') return -1;
    return b.events.length - a.events.length || a.label.localeCompare(b.label, 'es');
  });
  return groups;
}

/**
 * Modal de incidencias (campana). Reusa el agrupado por persona y Reintentar; ya no ocupa el cuerpo
 * de la pantalla.
 */
function StuckIncidenciasDialog({
  novedades,
  stuck,
  stuckLoading,
  stuckError,
  requeuing,
  requeuingAll,
  onRequeue,
  onRequeueAll,
  requeueAllDisabledReason,
  showCompany,
  companyName,
  onRetryLoad,
  onClose,
}: {
  /** Bug #15224 — personas cuya validación necesita una acción. */
  novedades: (atascadas: { total: number; pendiente: boolean; content: ReactNode }) => ReactNode;
  stuck: StuckIdentityValidationsResponse | null;
  stuckLoading: boolean;
  stuckError: string | null;
  requeuing: Set<string>;
  requeuingAll: boolean;
  onRequeue: (event: StuckIdentityValidation) => void;
  onRequeueAll: () => void;
  /** HU #12707 (AC7) — en «Todas» reintentar TODAS exige elegir una compañía: se explica por qué. */
  requeueAllDisabledReason: string | null;
  /** HU #12707 (AC7) — «Todas»: cada incidencia muestra su compañía. */
  showCompany: boolean;
  companyName: (event: StuckIdentityValidation) => string;
  onRetryLoad: () => void;
  onClose: () => void;
}) {
  const total = stuck?.total ?? 0;
  useBloqueoScroll(true);
  // Escape cierra y el foco no se sale del diálogo (regla de modales).
  const panelRef = useRef<HTMLDivElement>(null);
  useTrampaFoco({ activa: true, contenedor: panelRef, onEscape: onClose, focoInicial: () => panelRef.current });
  return (
    <div
      className={`fixed inset-0 z-50 grid place-items-center p-2 sm:p-6 ${MODAL_VELO_CLS}`}
      role="presentation"
      onClick={onClose}
    >
      <div
        ref={panelRef}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-labelledby="incidencias-title"
        className={`${DIALOGO_PANEL} flex h-[88dvh] w-full max-w-3xl flex-col outline-none sm:h-[40rem] sm:max-h-[88dvh]`}
        onClick={(e) => e.stopPropagation()}
      >
        {/* La X sigue primera en el orden de foco; se pinta sobre la franja, arriba a la derecha. */}
        <button
          type="button"
          onClick={onClose}
          aria-label="Cerrar"
          className={`${MODAL_CERRAR_CLS} z-[2]`}
        >
          <Icono nombre="cerrar" className="h-5 w-5" />
        </button>
        <div className={`${MODAL_CABECERA_CLS}`}>
          <span aria-hidden="true" className={DIALOGO_FRANJA_CIRCULO} />
          <Icono nombre="alerta" disco size={52} />
          <h2 id="incidencias-title" className={MODAL_TITULO_CLS}>
            Gestión de incidencias en validaciones
          </h2>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto overscroll-contain p-4 sm:p-6">
        {novedades({ total, pendiente: stuckLoading || Boolean(stuckError), content: (
          <>
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-[13px] leading-snug opacity-70">
              {stuckError
                ? 'No se pudieron cargar las validaciones atascadas.'
                : total > 0
                  ? `Se detectaron ${total} proceso${total === 1 ? '' : 's'} atascado${total === 1 ? '' : 's'} por agotamiento de reintentos automáticos con el proveedor de identidad o el encadenamiento de firma/FUR.`
                  : 'No hay validaciones de identidad atascadas en este momento.'}
            </p>
          </div>
          {total > 1 ? (
            <div className="flex shrink-0 flex-col items-end gap-1">
              <button
                type="button"
                onClick={onRequeueAll}
                disabled={requeuingAll || requeueAllDisabledReason !== null}
                className="h-11 shrink-0 rounded-xl px-6 text-[13px] font-semibold text-white bg-flit-alert disabled:opacity-50 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
                aria-label="Reintentar todas las validaciones atascadas"
                aria-describedby={requeueAllDisabledReason ? 'requeue-all-reason' : undefined}
              >
                {requeuingAll ? 'Reencolando…' : 'Reintentar todos'}
              </button>
              {requeueAllDisabledReason ? (
                <span id="requeue-all-reason" className="max-w-[16rem] text-right text-[11px] opacity-70">
                  {requeueAllDisabledReason}
                </span>
              ) : null}
            </div>
          ) : null}
        </div>

        {stuckLoading ? (
          <div className="grid min-h-[20rem] place-items-center">
            <CarLoader grande label="Cargando incidencias…" />
          </div>
        ) : null}

        {stuckError ? (
          <div
            className="mt-4 rounded-2xl border p-4 text-sm"
            style={{ borderColor: 'var(--badge-warning-border)', background: 'var(--badge-warning-bg)', color: 'var(--badge-warning-fg)' }}
            role="alert"
            aria-label="Error al cargar validaciones atascadas"
          >
            <p className="font-semibold">No se pudieron cargar las validaciones atascadas.</p>
            <p className="mt-1 opacity-80">{stuckError}</p>
            <button
              type="button"
              onClick={onRetryLoad}
              className="mt-2 rounded-lg px-3 py-1.5 text-xs font-semibold text-white bg-flit-alert"
            >
              Reintentar
            </button>
          </div>
        ) : null}

        {!stuckLoading && !stuckError && stuck && stuck.total > 0 ? (
          <div className="mt-4">
            <StuckEventsBanner
              stuck={stuck}
              requeuing={requeuing}
              requeuingAll={requeuingAll}
              onRequeue={onRequeue}
              onRequeueAll={onRequeueAll}
              showCompany={showCompany}
              companyName={companyName}
              embedded
            />
          </div>
        ) : null}
          </>
        ) })}
        </div>
      </div>
    </div>
  );
}

/**
 * Banner de validaciones de identidad ATASCADAS (dead-letter). En `embedded` se pinta dentro del
 * modal de la campana (sin banda naranja a pantalla completa).
 */
function StuckEventsBanner({
  stuck,
  requeuing,
  requeuingAll,
  onRequeue,
  onRequeueAll,
  showCompany = false,
  companyName,
  embedded = false,
}: {
  stuck: StuckIdentityValidationsResponse;
  requeuing: Set<string>;
  requeuingAll: boolean;
  onRequeue: (event: StuckIdentityValidation) => void;
  onRequeueAll: () => void;
  showCompany?: boolean;
  companyName?: (event: StuckIdentityValidation) => string;
  embedded?: boolean;
}) {
  const groups = groupStuckByPerson(stuck.stuck);
  const [openKeys, setOpenKeys] = useState<Set<string>>(() => new Set());
  const [openPanel, setOpenPanel] = useState(embedded);

  const toggleGroup = (key: string) => {
    setOpenKeys((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });
  };

  const list = (
          <div id="stuck-panel" className={embedded ? 'mt-1' : 'mt-2 pl-6'}>
          {!embedded ? (
          <p className="text-xs opacity-80">
            Agotaron {stuck.maxDeliveryAttempts} reintentos automáticos —el envío al proveedor de identidad o
            el encadenamiento de firma/FUR. Reencólalas para que el sistema las procese de nuevo.
          </p>
          ) : null}
          <ul className="mt-2 max-h-[40dvh] space-y-3 overflow-y-auto overscroll-contain pr-1" aria-label="Eventos atascados agrupados por persona">
            {groups.map((group) => {
              const open = openKeys.has(group.key);
              const panelId = `stuck-group-${group.key}`;
              return (
                <li key={group.key} className="rounded-2xl border border-border bg-card p-4">
                  <button
                    type="button"
                    onClick={() => toggleGroup(group.key)}
                    className="flex w-full items-center justify-between gap-2 px-1 py-1 text-left text-[13px] font-bold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
                    aria-expanded={open}
                    aria-controls={panelId}
                  >
                    <span className="min-w-0 truncate uppercase">
                      {group.label}
                      <span className="ml-1.5 font-medium opacity-70">
                        · {group.events.length} evento{group.events.length === 1 ? '' : 's'}
                      </span>
                    </span>
                    <span className="flex items-center gap-2">
                      <span
                        {...etiquetaKit({ c: 'var(--badge-pending-border)', ct: 'var(--badge-pending-fg)' })}
                      >
                        {group.events.length} evento{group.events.length === 1 ? '' : 's'} pendiente
                        {group.events.length === 1 ? '' : 's'}
                      </span>
                    <Icono nombre="abajo" className={`h-4 w-4 shrink-0 transition-transform ${open ? 'rotate-180' : ''}`} />
                    </span>
                  </button>
                  {open && (
                    <ul id={panelId} className="space-y-2 pt-3">
                      {group.events.map((e) => (
                        <StuckRow
                          key={e.id}
                          event={e}
                          busy={requeuing.has(e.id)}
                          onRequeue={onRequeue}
                          company={showCompany && companyName ? companyName(e) : null}
                        />
                      ))}
                    </ul>
                  )}
                </li>
              );
            })}
          </ul>
        </div>
  );

  if (embedded) {
    return (
      <section aria-label="Validaciones de identidad atascadas">
        <p className="sr-only" role="status">
          {stuck.total} validación{stuck.total === 1 ? '' : 'es'} de identidad atascada
          {stuck.total === 1 ? '' : 's'}
        </p>
        {list}
      </section>
    );
  }

  return (
    <section
      className="rounded-2xl border px-3 py-2 shrink-0"
      style={{ borderColor: 'var(--badge-warning-border)', background: 'var(--badge-warning-bg)' }}
      aria-label="Validaciones de identidad atascadas"
    >
      <div className="flex items-center gap-2">
        <Icono nombre="alerta" className="h-4 w-4 shrink-0" style={{ color: 'var(--badge-warning-fg)' }} />
        <button
          type="button"
          onClick={() => setOpenPanel((v) => !v)}
          aria-expanded={openPanel}
          aria-controls="stuck-panel"
          className="flex min-w-0 flex-1 items-center gap-1.5 text-left text-xs font-semibold focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
          style={{ color: 'var(--badge-warning-fg)' }}
        >
          <span className="truncate" role="status" aria-live="polite">
            {stuck.total} validación{stuck.total === 1 ? '' : 'es'} de identidad atascada
            {stuck.total === 1 ? '' : 's'}
          </span>
          <Icono nombre="abajo" className={`h-3.5 w-3.5 shrink-0 transition-transform ${openPanel ? 'rotate-180' : ''}`} />
        </button>
        {stuck.total > 1 && (
          <button
            type="button"
            onClick={onRequeueAll}
            disabled={requeuingAll}
            className="flex shrink-0 items-center gap-1 rounded-lg border px-2.5 py-1 text-xs font-semibold disabled:opacity-50 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
            style={{ borderColor: 'var(--badge-warning-border)', color: 'var(--badge-warning-fg)' }}
            aria-label="Reintentar todas las validaciones atascadas"
          >
            <Icono nombre="reintento" className={`h-3 w-3 ${requeuingAll ? 'animate-spin' : ''}`} />
            {requeuingAll ? 'Reencolando…' : 'Reintentar todos'}
          </button>
        )}
      </div>
      {openPanel ? list : null}
    </section>
  );
}

function StuckRow({
  event,
  busy,
  onRequeue,
  company,
}: {
  event: StuckIdentityValidation;
  busy: boolean;
  onRequeue: (event: StuckIdentityValidation) => void;
  /** HU #12707 (AC7) — compañía del evento cuando la vista mezcla compañías («Todas»). */
  company: string | null;
}) {
  // El envío al proveedor (Kyverum) vs. el encadenamiento async firma/FUR son etapas distintas; etiquetar
  // ayuda al gestor a entender qué se trabó. Default 'encadenamiento' si el backend no lo envía (transición).
  const esEnvio = event.kind === 'envio';
  const kindLabel = esEnvio ? 'Envío a proveedor' : 'Firma · FUR';
  return (
    <li
      className="flex items-center justify-between gap-3 rounded-xl border bg-card px-3 py-2 text-xs"
      style={{ borderColor: 'var(--badge-warning-border)' }}
    >
      <span className="min-w-0 truncate">
        <span
          {...etiquetaKit('warning', { className: 'mr-1.5 align-middle' })}
        >
          {kindLabel}
        </span>
        {company ? <span className="mr-1.5 font-semibold text-flit-brand-ink">{company} ·</span> : null}
        <span className="font-medium">{event.name ?? 'Persona no disponible'}</span>
        <span className="opacity-60">
          {event.documentNumber ? ` · ${maskDoc(event.documentType ?? '', event.documentNumber)}` : ''}
          {' · '}
          {event.attempts} intentos · {formatFecha(event.occurredAt)}
        </span>
      </span>
      <button
        type="button"
        onClick={() => onRequeue(event)}
        disabled={busy}
        className="flex shrink-0 items-center gap-1 rounded-lg px-2.5 py-1 font-semibold text-white bg-flit-alert disabled:opacity-50 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2"
        aria-label={`Reintentar la validación de ${event.name ?? 'persona no disponible'}`}
      >
        <Icono nombre="reintento" className={`h-3 w-3 ${busy ? 'animate-spin' : ''}`} />
        {busy ? 'Reencolando…' : 'Reintentar'}
      </button>
    </li>
  );
}

/**
 * Franja de Identidad con el embudo del kit (la misma de Trámites, `FranjaEstados`): el disco de cada estado, el nombre
 * y la cifra. Pulsar Aprobadas, En proceso o Rechazadas filtra la lista por ese estado (y otra vez lo quita); «Total
 * personas» quita el filtro. «En proceso» filtra enviado + en_proceso, que es lo que suma su cifra. Las cifras son
 * PERSONAS (estado de la validación más reciente) y no cambian al filtrar por estado.
 */
const FRANJA_IDENTIDAD: readonly {
  clave: string;
  /** Valor del filtro de estado ('' = quitar el filtro). */
  estado: string;
  label: string;
  icono: string;
  estilo: { bg: string; color: string };
  acento: string;
}[] = [
  {
    clave: 'total',
    estado: '',
    label: 'Total personas',
    icono: '/assets/kit/modulo/identidad.svg',
    estilo: ESTADO_CHIP_STYLES.preparado,
    acento: estadoAcentoVar('preparado'),
  },
  {
    clave: 'aprobado',
    estado: 'aprobado',
    label: 'Aprobadas',
    icono: ESTADO_ICONO.aprobado,
    estilo: ESTADO_CHIP_STYLES.aprobado,
    acento: estadoAcentoVar('aprobado'),
  },
  {
    clave: 'en_proceso',
    estado: ESTADO_EN_CURSO,
    label: 'En proceso',
    icono: '/assets/kit/estado-pendiente.svg',
    estilo: ESTADO_CHIP_STYLES.subsanacion,
    acento: estadoAcentoVar('subsanacion'),
  },
  {
    clave: 'rechazado',
    estado: 'rechazado',
    label: 'Rechazadas',
    icono: ESTADO_ICONO.rechazado,
    estilo: ESTADO_CHIP_STYLES.rechazado,
    acento: estadoAcentoVar('rechazado'),
  },
];

function FranjaIdentidad({
  stats,
  totalPersonas,
  loading,
  estadoAplicado,
  onElegir,
}: {
  stats: BiometricValidationStats | null;
  totalPersonas: number;
  loading: boolean;
  /** Valor del filtro de estado aplicado ('' = ninguno). */
  estadoAplicado: string;
  onElegir: (estado: string) => void;
}) {
  const cifra = (clave: string): number | null => {
    if (loading) return null;
    switch (clave) {
      case 'total':
        return totalPersonas;
      case 'aprobado':
        return stats?.aprobadas ?? 0;
      case 'en_proceso':
        return stats?.enProceso ?? 0;
      default:
        return stats?.rechazadas ?? 0;
    }
  };
  const items: FranjaItem[] = FRANJA_IDENTIDAD.map((f) => {
    const n = cifra(f.clave);
    return {
      key: f.clave,
      label: f.label,
      icon: f.icono,
      count: n,
      ariaLabel:
        f.clave === 'total'
          ? `Total personas: ${n ?? 0}. Quitar el filtro de estado`
          : `${f.label}: ${n ?? 0} persona${n === 1 ? '' : 's'}. Filtrar la lista`,
      activeBg: f.estilo.bg,
      activeColor: f.estilo.color,
      acento: f.acento,
    };
  });
  // Solo se resalta la cifra que corresponde al filtro de estado aplicado (uno puesto desde «+ Filtro» que no
  // está en la franja, como Expirado, no resalta ninguna).
  const seleccionada = FRANJA_IDENTIDAD.find((f) => f.estado && f.estado === estadoAplicado)?.clave ?? '';
  return (
    <FranjaEstados
      items={items}
      selected={seleccionada}
      onSelect={(clave) => onElegir(FRANJA_IDENTIDAD.find((f) => f.clave === clave)?.estado ?? '')}
      ariaLabel="Personas por estado de identidad"
    />
  );
}

/**
 * Anchos relativos de las columnas visibles (HU #12707), en porcentaje para un `<colgroup>`.
 * Bug #13055 — antes eran `fr` de una grilla de div; con `table-fixed` se conservan las proporciones y
 * el contenido puede truncarse dentro de cada celda.
 */
function anchosColumnas(
  columns: readonly IdentidadColumnKey[],
  widths: Readonly<Record<string, number>> = {},
): string[] {
  const fr = (w: string) => Number(/([\d.]+)fr/.exec(w)?.[1] ?? 1);
  const pesos = [
    ...columns.map((key) =>
      fr(key === 'compania' ? COMPANIA_COLUMN.width : (IDENTIDAD_COLUMNS.find((c) => c.key === key)?.width ?? 'minmax(0,1fr)')),
    ),
    fr(ACCIONES_WIDTH),
  ];
  // HU #14741 — una columna con ancho propio es de ancho exacto; el resto se reparte lo que queda.
  const propios = columns.map((key) => widths[key]);
  const pxFijos = propios.reduce<number>((sum, w) => sum + (w ?? 0), 0);
  const totalFlex = pesos.reduce((sum, w, i) => sum + (propios[i] ? 0 : w), 0);
  return pesos.map((w, i) => {
    if (propios[i]) return `${propios[i]}px`;
    const percent = (w / totalFlex) * 100;
    return pxFijos > 0
      ? `calc(${percent.toFixed(4)}% - ${((percent / 100) * pxFijos).toFixed(2)}px)`
      : `${percent.toFixed(2)}%`;
  });
}

function columnLabel(key: IdentidadColumnKey): string {
  return key === 'compania' ? COMPANIA_COLUMN.label : (IDENTIDAD_COLUMNS.find((c) => c.key === key)?.label ?? key);
}

type CompanyLabelFn = (
  tenantId: string | undefined,
  tenantName: string | null | undefined,
) => { nombre: string; nit: string | null };

/**
 * Única grilla del módulo: una fila por PERSONA (documento), sin repetir cédula. Cada fila muestra los
 * datos de la validación MÁS RECIENTE del grupo; "Ver proceso" abre el historial multi-validación de
 * esa persona, donde vive el desglose por validación con sus bitácoras.
 */
function PersonasTable({
  rows,
  columns,
  columnWidths,
  esSoloConsulta,
  companyLabel,
  now,
  resendMeta,
  onOpenPerson,
  onEdit,
  onResendClick,
  onRetryClick,
  onNewFor,
  canAdminReenviar,
  canReenviarMandatario,
  onAdminReenviarClick,
  canVencer,
  onVencerClick,
}: {
  rows: TenantBiometricPerson[];
  columns: readonly IdentidadColumnKey[];
  /** HU #14741 — anchos ajustables por columna. */
  columnWidths: ColumnWidthsState;
  /** HU #12709 — ¿la fila de esta compañía es de solo consulta (hija vista por la cabeza)? */
  esSoloConsulta: (tenantId: string | undefined) => boolean;
  companyLabel: CompanyLabelFn;
  now: number;
  resendMeta: Record<string, ResendMeta>;
  /** HU #12707 (AC6) — con la compañía de la fila: la misma cédula puede estar en dos compañías. */
  onOpenPerson: (
    documentType: string,
    documentNumber: string,
    tenantId: string | undefined,
    mandatario: boolean,
  ) => void;
  onEdit: (row: TenantBiometricValidation) => void;
  onResendClick: (row: TenantBiometricValidation) => void;
  onRetryClick: (row: TenantBiometricValidation) => void;
  onNewFor: (row: TenantBiometricValidation) => void;
  /** HU #12164 (AC1) — permiso `AdminTramiteReenviarValidacion`: gatea "Reenviar" en filas de trámite. */
  canAdminReenviar: boolean;
  /** Bug #15279 — reenviar la validación propia de un mandatario. */
  canReenviarMandatario?: boolean;
  onAdminReenviarClick: (row: TenantBiometricValidation) => void;
  /** HU #13825 — «Vencer»: solo Super Admin. */
  canVencer: boolean;
  onVencerClick: (row: TenantBiometricValidation) => void;
}) {
  const byLatestId = new Map(rows.map((r) => [r.latestValidationId, r]));
  const mapped: TenantBiometricValidation[] = rows.map((p) => ({
    id: p.latestValidationId,
    tenantId: p.tenantId,
    tenantName: p.tenantName,
    instanceId: p.instanceId,
    referenceNumber: p.referenceNumber,
    modalidad: p.modalidad,
    partyRole: p.partyRole,
    name: p.name,
    documentType: p.documentType,
    documentNumber: p.documentNumber,
    status: p.status,
    score: p.score,
    provider: p.provider,
    expired: p.expired,
    createdAt: p.createdAt,
    validatedAt: p.validatedAt,
    validUntil: p.validUntil,
    daysRemaining: p.daysRemaining,
    captureUrl: p.captureUrl,
    linkExpiresAt: p.linkExpiresAt,
    // El DTO agrupado declara email como string; vacío = el backend aún no lo tiene → "—" en la celda.
    email: p.email || null,
    // HU #11505 — opcionales: el backend de esta vista aún no los envía (AC4, ver tipo en procedure-runtime.ts).
    intentos: p.intentos,
    maxIntentos: p.maxIntentos,
    rondas: p.rondas,
    rondasMaximas: p.rondasMaximas,
    limiteRondasActivo: p.limiteRondasActivo,
    esMandatario: p.esMandatario,
    puedeRevalidar: p.puedeRevalidar,
  }));

  const counts = new Map(rows.map((r) => [r.latestValidationId, r.validationCount]));

  return (
    <ValidacionesTable
      rows={mapped}
      columns={columns}
      columnWidths={columnWidths}
      esSoloConsulta={esSoloConsulta}
      companyLabel={companyLabel}
      now={now}
      resendMeta={resendMeta}
      validationCounts={counts}
      onViewProcess={(latestValidationId) => {
        const person = byLatestId.get(latestValidationId);
        if (person) {
          onOpenPerson(person.documentType, person.documentNumber, person.tenantId, person.esMandatario === true);
        }
      }}
      onEdit={onEdit}
      onResendClick={onResendClick}
      onRetryClick={onRetryClick}
      onNewFor={onNewFor}
      canAdminReenviar={canAdminReenviar}
      canReenviarMandatario={canReenviarMandatario}
      onAdminReenviarClick={onAdminReenviarClick}
      canVencer={canVencer}
      onVencerClick={onVencerClick}
    />
  );
}

/** Tabla de validaciones. Cada fila es no navegable; el proceso se abre desde Acciones. */
function ValidacionesTable({
  rows,
  columns,
  columnWidths,
  esSoloConsulta,
  companyLabel,
  now,
  resendMeta,
  validationCounts,
  onViewProcess,
  onEdit,
  onResendClick,
  onRetryClick,
  onNewFor,
  canAdminReenviar,
  canReenviarMandatario,
  onAdminReenviarClick,
  canVencer,
  onVencerClick,
}: {
  rows: TenantBiometricValidation[];
  columns: readonly IdentidadColumnKey[];
  columnWidths: ColumnWidthsState;
  esSoloConsulta: (tenantId: string | undefined) => boolean;
  companyLabel: CompanyLabelFn;
  now: number;
  resendMeta: Record<string, ResendMeta>;
  validationCounts: Map<string, number>;
  onViewProcess: (id: string) => void;
  onEdit: (row: TenantBiometricValidation) => void;
  onResendClick: (row: TenantBiometricValidation) => void;
  onRetryClick: (row: TenantBiometricValidation) => void;
  onNewFor: (row: TenantBiometricValidation) => void;
  canAdminReenviar: boolean;
  /** Bug #15279 — reenviar la validación propia de un mandatario. */
  canReenviarMandatario?: boolean;
  onAdminReenviarClick: (row: TenantBiometricValidation) => void;
  /** HU #13825 — «Vencer»: solo Super Admin. */
  canVencer: boolean;
  onVencerClick: (row: TenantBiometricValidation) => void;
}) {
  const anchos = anchosColumnas(columns, columnWidths.widths);
  // Ancho mínimo proporcional a las columnas visibles: con pocas no fuerza scroll horizontal.
  const propiosPx = columns.reduce((sum, key) => sum + (columnWidths.widths[key] ?? 0), 0);
  const sinAjustar = columns.filter((key) => !columnWidths.widths[key]).length + 1;
  const minWidth = Math.max(640, propiosPx + 100 * sinAjustar);
  return (
    <div className="overflow-x-auto shrink-0">
      {/* Bug #13055 — tabla homologada con el modelo de trámites: `<table>` semántica (antes grilla de
          div), cabecera #DFE5ED fija y filas-tarjeta con sombra azul al pasar el puntero. */}
      <table
        aria-label="Validaciones de identidad"
        className="text-xs"
        style={{
          width: '100%',
          borderCollapse: 'separate',
          borderSpacing: '0 8px',
          tableLayout: 'fixed',
          minWidth: `${minWidth}px`,
        }}
      >
        <colgroup>
          {anchos.map((w, i) => (
            <col key={i} style={{ width: w }} />
          ))}
        </colgroup>
        <thead>
          <tr>
            {[...columns.map((key) => columnLabel(key)), 'Acciones'].map((label, i, arr) => {
              const key = columns[i];
              return (
                <th
                  key={label}
                  scope="col"
                  className={`${TABLA_HEADER_CELL_CLS} ${i === 0 ? 'rounded-l-xl' : ''} ${i === arr.length - 1 ? 'rounded-r-xl' : ''}`}
                  style={{ background: TABLA_HEADER_BG, color: TABLA_HEADER_FG }}
                >
                  {label}
                  {key ? (
                    <ColumnResizeHandle
                      label={label}
                      width={columnWidths.widths[key] ?? IDENTIDAD_COL_DEFAULT_PX}
                      min={IDENTIDAD_COL_MIN_PX}
                      onPreview={(px) => columnWidths.preview(key, px)}
                      onCommit={(px) => columnWidths.commit(key, px)}
                      onReset={() => columnWidths.reset(key)}
                    />
                  ) : null}
                </th>
              );
            })}
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <ValidacionRow
              key={r.id}
              row={r}
              columns={columns}
              soloConsulta={esSoloConsulta(r.tenantId)}
              companyLabel={companyLabel}
              now={now}
              resendMeta={resendMeta[r.id] ?? { count: 0, cooldownUntil: null }}
              validationCount={validationCounts.get(r.id) ?? 1}
              onViewProcess={() => onViewProcess(r.id)}
              onEdit={onEdit}
              onResendClick={onResendClick}
              onRetryClick={onRetryClick}
              onNewFor={onNewFor}
              canAdminReenviar={canAdminReenviar}
              canReenviarMandatario={canReenviarMandatario}
              onAdminReenviarClick={onAdminReenviarClick}
              canVencer={canVencer}
              onVencerClick={onVencerClick}
            />
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ValidacionRow({
  row: r,
  columns,
  soloConsulta,
  companyLabel,
  now,
  resendMeta,
  validationCount,
  onViewProcess,
  onEdit,
  onResendClick,
  onRetryClick,
  onNewFor,
  canAdminReenviar,
  canReenviarMandatario,
  onAdminReenviarClick,
  canVencer,
  onVencerClick,
}: {
  row: TenantBiometricValidation;
  columns: readonly IdentidadColumnKey[];
  /** HU #12709 (AC3) — fila de una compañía hija: solo «Ver proceso», con el distintivo visible. */
  soloConsulta: boolean;
  companyLabel: CompanyLabelFn;
  now: number;
  resendMeta: ResendMeta;
  validationCount: number;
  onViewProcess: () => void;
  onEdit: (row: TenantBiometricValidation) => void;
  onResendClick: (row: TenantBiometricValidation) => void;
  onRetryClick: (row: TenantBiometricValidation) => void;
  onNewFor: (row: TenantBiometricValidation) => void;
  canAdminReenviar: boolean;
  /** Bug #15279 — reenviar la validación propia de un mandatario. */
  canReenviarMandatario?: boolean;
  onAdminReenviarClick: (row: TenantBiometricValidation) => void;
  /** HU #13825 — «Vencer»: solo Super Admin. */
  canVencer: boolean;
  onVencerClick: (row: TenantBiometricValidation) => void;
}) {
  // Estado EFECTIVO: una validación no aprobada con el enlace vencido se lee "Expirado" aunque el
  // backend la conserve como enviada o en proceso (`expired` ya aplica esa regla). Los KPIs cuentan
  // por este mismo criterio: si la fila y el contador usaran estados distintos, no cuadrarían.
  const estado: BiometricEstado = r.expired && r.status !== 'aprobado' ? 'expirado' : r.status;
  const meta = ESTADO_META[estado] ?? ESTADO_META.enviado;
  // Bug #14720 — intentos de captura del enlace vigente (los mismos del detalle). Ambos campos son
  // opcionales: si falta cualquiera, se omite el contador (nunca se pinta NaN/undefined/"0 / 0").
  const intentosInfo =
    typeof r.intentos === 'number' &&
    Number.isFinite(r.intentos) &&
    typeof r.maxIntentos === 'number' &&
    Number.isFinite(r.maxIntentos)
      ? { intentos: r.intentos, maxIntentos: r.maxIntentos }
      : null;
  // Un rechazo con intentos AGOTADOS (intentos >= maxIntentos) es legítimo; uno con intentos DISPONIBLES
  // es el rechazo prematuro del Bug #11503 (congelaba en `rechazado` al primer intento fallido). La
  // distinción tiene que leerse por TEXTO (WCAG 2.1 AA), no solo por color: cambia label + tone.
  let badgeLabel: string = meta.label;
  // Etiqueta de la CELDA: corta para los estados largos (el texto completo queda en title/aria-label y en
  // el detalle «Ver proceso»). El chip va siempre en una sola línea: un texto partido lo empujaba hacia abajo.
  let badgeCelda: string = meta.shortLabel ?? meta.label;
  let badgeTone: StatusTone = meta.tone;
  // Un rechazo que llega a la lista es final: se rotula solo «Rechazado».
  // Bajo el estado van los intentos del enlace; la columna Rondas cuenta los enlaces enviados.
  if (estado === 'rechazado' && intentosInfo != null) {
    badgeLabel = meta.label;
    badgeCelda = meta.shortLabel ?? meta.label;
    badgeTone = 'danger';
  }
  // Validación PROPIA del mandatario: se lista aparte y solo se consulta (se gestiona desde su ficha).
  const esMandatario = r.esMandatario === true;
  const modalidad = esMandatario
    ? 'Mandatario'
    : r.modalidad
      ? (familiaLabel(r.modalidad))
      : 'Prevalidación';
  const provider = PROVIDER_LABEL[r.provider] ?? r.provider;
  const parte = r.partyRole ? ` (${r.partyRole})` : '';
  const vigencia = vigenciaBadge(r.daysRemaining);
  const refLabel = r.referenceNumber ?? '—';
  const emailLabel = r.email ?? '—';
  const enlaceUtilizable = tieneEnlaceUtilizable(r, now);
  const ariaLabel =
    (columns.includes('compania') ? `Compañía ${companyLabel(r.tenantId, r.tenantName).nombre}. ` : '') +
    (soloConsulta ? `${ETIQUETA_SOLO_CONSULTA}. ` : '') +
    `Validación de ${r.name}${parte}, trámite ${refLabel} (${modalidad}), ` +
    `proveedor ${provider}, correo ${emailLabel}, estado ${badgeLabel}` +
    (intentosInfo ? `, intentos ${intentosInfo.intentos} de ${intentosInfo.maxIntentos}` : '') +
    (typeof r.rondas === 'number' && typeof r.rondasMaximas === 'number'
      ? `, rondas ${r.rondas} de ${r.rondasMaximas}`
      : '') +
    (r.score != null ? `, score ${r.score}` : '') +
    (r.status === 'rechazado' && r.rejectionReason ? `, motivo: ${r.rejectionReason}` : '') +
    `, registrada ${formatFecha(r.createdAt)}` +
    (r.validatedAt ? `, aprobada ${formatFechaCorta(r.validatedAt)}` : '') +
    (r.validUntil ? `, vigente hasta ${formatFechaCorta(r.validUntil)}` : '') +
    (vigencia
      ? `, ${
          vigencia.label === 'Vencida'
            ? 'vigencia vencida'
            : r.daysRemaining != null
              ? `vigencia: ${vigencia.label}, ${r.daysRemaining} días restantes`
              : `vigencia: ${vigencia.label}`
        }`
      : '') +
    (r.instanceId ? '.' : esMandatario ? '. Validación propia del mandatario.' : '. Prevalidación standalone.') +
    (validationCount > 1 ? ` ${validationCount} validaciones en el historial de la persona.` : '');

  // HU #10944 (D12/AC3) — pertenece a un trámite ⇒ solo lectura: editar/reenviar viven en el trámite.
  const isTramite = r.instanceId !== null;
  // HU #10944 (D9/AC4) — aprobada (vigente o vencida) ⇒ editar/reenviar bloqueados; se ofrece "Nueva".
  const isApproved = r.status === 'aprobado';
  const admiteReenvio = estadoAdmiteReenvio(r);

  const resendDisabledReason = motivoReenvioBloqueado(resendMeta, now, rondasDeFila(r));

  const actionItems: ActionsMenuItem[] = [
    {
      key: 'proceso',
      label: 'Ver proceso',
      icon: ICONO_RUTA,
      onSelect: onViewProcess,
    },
  ];

  // Bug #15314 — en una validación de trámite «Editar» no abre formulario: dice en qué trámite se corrige.
  if (isTramite) {
    actionItems.push({
      key: 'editar',
      label: 'Editar',
      icon: iconoComo("lapiz"),
      onSelect: () => onEdit(r),
    });
  }

  if (!isTramite && isApproved && !esMandatario && vigencia?.label === 'Vencida') {
    // Bug #15279 — vencida: se reenvía, igual que la de un trámite.
    actionItems.push({
      key: 'reenviar',
      label: 'Reenviar validación',
      icon: iconoComo("radicacion"),
      onSelect: () => onResendClick(r),
    });
  } else if (!isTramite && isApproved) {
    actionItems.push({
      key: 'nueva',
      label: 'Nueva prevalidación',
      icon: iconoComo("biometria"),
      onSelect: () => onNewFor(r),
    });
  } else if (!isTramite && admiteEdicionDeDatos(r)) {
    actionItems.push({
      key: 'editar',
      label: 'Editar',
      icon: iconoComo("lapiz"),
      onSelect: () => onEdit(r),
    });
  }

  if (isTramite) {
    // Validación de trámite terminada mal: sin esta salida el trámite se queda atascado — la identidad
    // no se puede reenviar por id (D12) y habría que entrar al wizard. Se lanza una validación NUEVA
    // para la parte, exactamente lo que hace "Reintentar validación" del paso de identidad.
    if (r.puedeRevalidar && canAdminReenviar) {
      // Bug #15279 — aprobada pero vencida y el trámite sin firma: antes no había cómo reenviar. Va antes
      // que el reintento por parte porque una aprobada vencida también puede venir con `expired`.
      actionItems.push({
        key: 'revalidar',
        label: 'Reenviar validación',
        icon: iconoComo("radicacion"),
        onSelect: () => onAdminReenviarClick(r),
      });
    } else if (!isApproved && esTerminalRecuperable(r)) {
      const sinParte = !r.partyRole;
      actionItems.push({
        key: 'reintentar',
        // Mismo rótulo que en las prevalidaciones: para el gestor la acción es "reenviar", aunque
        // por dentro sean endpoints distintos (aquí nace una validación nueva para la parte).
        label: 'Reenviar validación',
        icon: sinParte ? iconoComo("reloj") : iconoComo("radicacion"),
        onSelect: () => onRetryClick(r),
        disabled: sinParte,
        disabledReason: sinParte
          ? 'La fila no identifica la parte del trámite: hazlo desde el trámite.'
          : undefined,
      });
    } else if (!isApproved && canAdminReenviar) {
      // HU #12164 (AC1) — validación de trámite PENDIENTE (enviada, en proceso o pendiente de envío,
      // sin llegar a un estado terminal): antes solo se podía reenviar desde el Dashboard de Trámites.
      // Aquí abre EXACTAMENTE el mismo modal/endpoint administrativo (HU #12161), no el reintento por
      // parte de arriba (D12 solo bloquea el mecanismo STANDALONE por id, no este endpoint admin
      // dedicado). Corrección QA: la condición usaba `admiteReenvio` (= `estadoAdmiteReenvio`), que
      // excluye deliberadamente 'en_proceso' para el mecanismo STANDALONE (reenviar invalidaría el
      // enlace que la persona ya está usando) — pero ese criterio no aplica aquí: el propio backend
      // (`AdminReenviarValidacionIdentidadHandler`) solo bloquea `validation.Status == Aprobado`, nada
      // más, así que 'en_proceso' es precisamente el caso central de esta HU (correo equivocado en una
      // validación que sigue en curso).
      actionItems.push({
        key: 'admin-reenviar',
        label: 'Reenviar validación',
        icon: iconoComo("radicacion"),
        onSelect: () => onAdminReenviarClick(r),
      });
    }
  } else if (admiteReenvio) {
    // Prevalidación standalone: mismo registro, enlace nuevo. Si el tope/cooldown lo impide se muestra
    // deshabilitada con el motivo, en vez de desaparecer sin explicación.
    actionItems.push({
      key: 'reenviar',
      label: 'Reenviar validación',
      icon: resendDisabledReason ? iconoComo("reloj") : iconoComo("radicacion"),
      onSelect: () => onResendClick(r),
      disabled: resendDisabledReason !== null,
      disabledReason: resendDisabledReason ?? undefined,
    });
  }

  // HU #13825 (AC1/AC4) — «Vencer» solo Super Admin y solo en identidades APROBADAS y VIGENTES
  // (vigencia > 0 días); la identidad de un mandatario no se vence desde este módulo.
  if (canVencer && isApproved && !esMandatario && r.daysRemaining != null && r.daysRemaining > 0) {
    actionItems.push({
      key: 'vencer',
      label: 'Vencer',
      icon: ICONO_VENCIDO,
      onSelect: () => onVencerClick(r),
    });
  }

  const compania = companyLabel(r.tenantId, r.tenantName);
  const cells: Record<IdentidadColumnKey, ReactNode> = {
    compania: (
      <div className="min-w-0">
        <span className="block truncate font-semibold" title={compania.nombre}>
          {compania.nombre}
        </span>
        {compania.nit ? <span className="block text-[10px] opacity-60 truncate">NIT {compania.nit}</span> : null}
      </div>
    ),
    tramite: (
      <div className="min-w-0">
        {r.referenceNumber ? (
          <span className="flex items-center gap-1 font-mono font-semibold text-flit-brand-ink">
            <span className="truncate">{r.referenceNumber}</span>
          </span>
        ) : (
          <span
            {...etiquetaKit('info', { className: 'max-w-full' })}
          >
            {esMandatario ? 'Mandatario' : 'Prevalidación'}
          </span>
        )}
      </div>
    ),
    persona: (
      <div className="min-w-0">
        <span className="block font-semibold truncate">{r.name}</span>
        {/* Subtítulo: solo lo que distingue a ESTA persona. El proveedor (siempre el mismo dentro de
            un tenant) se sacó de la fila — truncaba el rol y el contador; se consulta en el detalle. */}
        {(r.partyRole || validationCount > 1) && (
          <span className="block text-[10px] opacity-60 truncate">
            {r.partyRole ?? ''}
            {r.partyRole && validationCount > 1 ? ' · ' : ''}
            {validationCount > 1 ? `${validationCount} validaciones` : ''}
          </span>
        )}
      </div>
    ),
    documento: (
      <div className="min-w-0 font-mono text-[11px] opacity-80 truncate">
        {r.documentType} {r.documentNumber}
      </div>
    ),
    correo: (
      <div className="min-w-0 text-[11px] opacity-80 truncate" title={emailLabel}>
        {emailLabel}
      </div>
    ),
    estado: (
      <div className="min-w-0">
        <StatusBadge label={badgeCelda} tone={badgeTone} ariaLabel={`Estado: ${badgeLabel}`} title={badgeLabel} className="gap-[5px] pl-2 pr-[18px] text-xs" />
        {/* HU #11505 (AC1) — contador de intentos, mismo criterio que el drawer. AC4: si falta
            `intentos` o `maxIntentos`, no se pinta nada (nunca NaN/undefined/"0 / 0"). */}
        {intentosInfo && (
          <span className="mt-0.5 block text-[10px] opacity-70">
            {intentosInfo.intentos} / {intentosInfo.maxIntentos} intentos
          </span>
        )}
        {r.status === 'rechazado' && r.rejectionReason && (
          <span className="mt-0.5 block text-[10px] opacity-70 truncate" title={r.rejectionReason}>
            {r.rejectionReason}
          </span>
        )}
      </div>
    ),
    rondas: (
      <div className="text-[11px] tabular-nums opacity-80">
        {typeof r.rondas === 'number' && typeof r.rondasMaximas === 'number'
          ? `${r.rondas} / ${r.rondasMaximas}`
          : '—'}
      </div>
    ),
    score: <div className="font-semibold">{r.score ?? '—'}</div>,
    registro: <div className="min-w-0 text-[10px] leading-tight opacity-80">{formatFecha(r.createdAt)}</div>,
    aprobacion: (
      <div className="min-w-0 text-[10px] leading-tight opacity-80">
        {r.validatedAt ? formatFechaCorta(r.validatedAt) : '—'}
      </div>
    ),
    vigencia: (
      <div className="min-w-0 text-[10px] leading-tight">
        {vigencia ? (
          <span
            title={r.validUntil ? formatFechaCorta(r.validUntil) : undefined}
            {...etiquetaKit(vigencia.tono)}
          >
            {vigencia.label}
          </span>
        ) : (
          <span className="opacity-80">—</span>
        )}
      </div>
    ),
    enlace: (
      <div className="min-w-0 text-[11px] leading-tight">
        {enlaceUtilizable ? (
          <span>Sí</span>
        ) : (
          <span className="opacity-70">No</span>
        )}
      </div>
    ),
  };

  // AC3 — fila de una hija: ni reenviar, ni editar, ni simular, ni iniciar, ni reintentar. Solo verla.
  // La del mandatario solo suma «Reenviar validación» (Bug #15279); editar se hace desde su ficha. El tope de
  // envíos de la prevalidación no le aplica.
  const menuItems = soloConsulta
    ? actionItems.filter((i) => i.key === 'proceso')
    : esMandatario
      ? actionItems
          .filter((i) => i.key === 'proceso' || (i.key === 'reenviar' && canReenviarMandatario))
          .map((i) => ({ ...i, disabled: false, disabledReason: undefined, icon: i.key === 'proceso' ? i.icon : iconoComo("radicacion") }))
      : actionItems;

  const celdaCls = 'border-y px-4 py-3 align-middle';
  const celdaStyle = { borderColor: 'var(--table-row-border)' };

  return (
    // Fila no navegable: el detalle/proceso se abre solo desde Acciones → Ver proceso.
    <tr aria-label={ariaLabel} className={`bg-card ${TABLA_ROW_HOVER_CLS}`}>
      {columns.map((key, i) => (
        <td
          key={key}
          className={`${celdaCls} ${i === 0 ? 'rounded-l-xl border-l' : ''}`}
          style={celdaStyle}
        >
          {cells[key]}
        </td>
      ))}
      <td className={`${celdaCls} rounded-r-xl border-r`} style={celdaStyle}>
        <div className="flex min-w-0 flex-col items-end gap-0.5">
          {soloConsulta ? (
            <StatusBadge label={ETIQUETA_SOLO_CONSULTA} tone="neutral" ariaLabel={ETIQUETA_SOLO_CONSULTA} />
          ) : null}
          <ActionsMenu
            ariaLabel={`Acciones de validación de ${r.name}`}
            items={menuItems}
            className="bg-card"
          />
        </div>
      </td>
    </tr>
  );
}
