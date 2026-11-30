// Cliente tipado del módulo Analytics · Dashboard (HU #10243 backend / #10247 frontend).
// Una función por endpoint del contrato `contracts/openapi/core-api.v1.yaml`.
import { apiFetch } from "./client";
import { downloadFile } from "./download";
import type {
  ActiveModulesResponse,
  AnalyticsOverviewParams,
  AnalyticsOverviewResponse,
  ExecutivePdfParams,
  MonthlyTrendParams,
  MonthlyTrendResponse,
  ProcedureDetailsPage,
  ProcedureDetailsParams,
  TopProducersParams,
  TopProducersResponse,
  ComparendosMetricsResponse,
  ComparendoNitItem,
  ComparendosNitListado,
  ResolucionNitItem,
} from "./types";

const base = "/api/v1/analytics";

/**
 * GET /overview — métricas por categoría/estado del tenant en el rango [from, to]
 * (RF01, RF02). El tenant se toma del claim JWT `tenant_id`; un SuperAdmin puede
 * indicar `tenantId` para consultar otra compañía (AC1). Lanza `ApiError` con el
 * status del backend (400 rango inválido, 403 tenant ajeno, 401 sin sesión).
 */
export function fetchAnalyticsOverview(
  params: AnalyticsOverviewParams,
  signal?: AbortSignal,
): Promise<AnalyticsOverviewResponse> {
  return apiFetch<AnalyticsOverviewResponse>(`${base}/overview`, {
    // BUG #12588 — un extremo vacío NO viaja: el backend lo interpreta como «sin acotar por ahí».
    query: { from: params.from || undefined, to: params.to || undefined, tenantId: params.tenantId },
    signal,
  });
}

/**
 * GET /productivity/top — ranking de radicadores por trámites enviados (RF07, HU #10248
 * AC2). Mismo modelo de tenant que el overview.
 */
export function fetchTopProducers(
  params: TopProducersParams,
  signal?: AbortSignal,
): Promise<TopProducersResponse> {
  return apiFetch<TopProducersResponse>(`${base}/productivity/top`, {
    query: { from: params.from, to: params.to, limit: params.limit, tenantId: params.tenantId },
    signal,
  });
}

/**
 * GET /monthly-trend — tendencia mensual de trámites por categoría (Dashboard).
 * SuperAdmin sin tenantId recibe datos de todas las compañías.
 */
export function fetchMonthlyTrend(
  params: MonthlyTrendParams,
  signal?: AbortSignal,
): Promise<MonthlyTrendResponse> {
  return apiFetch<MonthlyTrendResponse>(`${base}/monthly-trend`, {
    query: { from: params.from, to: params.to, tenantId: params.tenantId },
    signal,
  });
}

/**
 * GET /procedures — detalle paginado de trámites filtrable por categoría y estado
 * (RF04, RF05, HU #10248 AC1). Devuelve la página y el `totalCount` del universo filtrado.
 */
export function fetchProcedureDetails(
  params: ProcedureDetailsParams,
  signal?: AbortSignal,
): Promise<ProcedureDetailsPage> {
  return apiFetch<ProcedureDetailsPage>(`${base}/procedures`, {
    query: {
      from: params.from,
      to: params.to,
      category: params.category,
      status: params.status,
      page: params.page,
      pageSize: params.pageSize,
      tenantId: params.tenantId,
    },
    signal,
  });
}

/**
 * GET /export/excel — descarga el .xlsx del detalle filtrado (RF06, HU #10249 AC1).
 * Usa los mismos filtros que `/procedures`. Lanza `ApiError` ante 4xx/5xx (AC3).
 */
export function exportAnalyticsExcel(params: ProcedureDetailsParams, signal?: AbortSignal): Promise<void> {
  return downloadFile(`${base}/export/excel`, {
    method: "GET",
    query: {
      from: params.from,
      to: params.to,
      category: params.category,
      status: params.status,
      tenantId: params.tenantId,
    },
    fallbackFilename: `tramites_${params.from}_${params.to}.xlsx`,
    signal,
  });
}

/**
 * POST /export/executive-pdf — descarga el PDF de Resumen Ejecutivo del periodo
 * (RF10, HU #10249 AC2). Lanza `ApiError` ante 4xx/5xx (AC3).
 */
export function exportExecutivePdf(params: ExecutivePdfParams, signal?: AbortSignal): Promise<void> {
  return downloadFile(`${base}/export/executive-pdf`, {
    method: "POST",
    body: { from: params.from, to: params.to, tenantId: params.tenantId },
    fallbackFilename: `resumen_ejecutivo_${params.from}_${params.to}.pdf`,
    signal,
  });
}

/**
 * GET /active-modules — flags de módulos activos del dashboard (Trámites/Comparendos/
 * Resoluciones) para el tenant del usuario autenticado (HU #12253, Feature #12249).
 * A diferencia del resto de este cliente, solo exige sesión (sin policy de Admin): el
 * backend resuelve el tenant desde el claim JWT; un SuperAdmin puede indicar `tenantId`
 * explícito. Lanza `ApiError` con el status del backend (400 SuperAdmin sin tenantId,
 * 403 tenant ajeno, 401 sin sesión).
 */
export function fetchActiveModules(tenantId?: string, signal?: AbortSignal): Promise<ActiveModulesResponse> {
  return apiFetch<ActiveModulesResponse>(`${base}/active-modules`, {
    query: { tenantId },
    signal,
  });
}

/**
 * GET /comparendos-metrics — valor y cantidad de comparendos y resoluciones por NIT (HU #14764, Feature #14763).
 * Un solo llamado alimenta las secciones «Estado de Comparendos» y «Estado de Resoluciones». `tenantId` solo
 * para SuperAdmin (obligatorio para él: sin él el backend responde 400). Lanza `ApiError`: 503 con
 * `code: "comparendos_unavailable"` si Comparendos no responde (solo esas secciones muestran el error), 403 si
 * una compañía pide otra empresa.
 */
export function fetchComparendosMetrics(tenantId?: string, signal?: AbortSignal): Promise<ComparendosMetricsResponse> {
  return apiFetch<ComparendosMetricsResponse>(`${base}/comparendos-metrics`, {
    query: { tenantId },
    signal,
  });
}

/** Parámetros de los listados por NIT (HU #14759): `tenantId` solo SuperAdmin; `pageSize` ∈ 10/20/30/50. */
export interface ComparendosNitListadoParams {
  tenantId?: string;
  page: number;
  pageSize: number;
  /** Texto: número o placa (comparendos) / número o comparendo de origen (resoluciones). */
  q?: string;
  /** Rango de fechas `YYYY-MM-DD`; una fecha inválida responde 400 `invalid_filter`. */
  from?: string;
  to?: string;
  /** Repetibles: un parámetro por valor (`status=A&status=B`); un organismo puede contener comas. */
  status?: string[];
  office?: string[];
}

function queryListadoNit(params: ComparendosNitListadoParams) {
  return {
    tenantId: params.tenantId,
    page: params.page,
    pageSize: params.pageSize,
    q: params.q || undefined,
    from: params.from || undefined,
    to: params.to || undefined,
    status: params.status?.length ? params.status : undefined,
    office: params.office?.length ? params.office : undefined,
  };
}

/**
 * GET /comparendos-metrics/{nitId}/comparendos — comparendos de un NIT, paginados (HU #14759). Mismas reglas de acceso
 * que `fetchComparendosMetrics`; además 404 `nit_not_found` y 503 `comparendos_unavailable`.
 */
export function fetchComparendosDeNit(
  nitId: string,
  params: ComparendosNitListadoParams,
  signal?: AbortSignal,
): Promise<ComparendosNitListado<ComparendoNitItem>> {
  return apiFetch<ComparendosNitListado<ComparendoNitItem>>(
    `${base}/comparendos-metrics/${encodeURIComponent(nitId)}/comparendos`,
    { query: queryListadoNit(params), signal },
  );
}

/** GET /comparendos-metrics/{nitId}/resoluciones — resoluciones de un NIT, paginadas (HU #14759). */
export function fetchResolucionesDeNit(
  nitId: string,
  params: ComparendosNitListadoParams,
  signal?: AbortSignal,
): Promise<ComparendosNitListado<ResolucionNitItem>> {
  return apiFetch<ComparendosNitListado<ResolucionNitItem>>(
    `${base}/comparendos-metrics/${encodeURIComponent(nitId)}/resoluciones`,
    { query: queryListadoNit(params), signal },
  );
}

// ── HU #12364 — estadísticas de la RED (Feature #12257) ─────────────────────────────────────────
//
// Rutas de #12359 bajo `/api/v1/tramites/network/stats/*`: MISMA respuesta que las de
// `/api/v1/analytics/*` más `scope.tenantIds` (los clientes efectivamente consultados). El alcance
// lo resuelve el servidor desde el JWT; el cliente NO manda `X-Tenant-Id` ni lista de tenants —
// solo `childTenantId` para acotar a UN cliente de la red (403 `network_child_out_of_scope` si es
// ajeno). Para quien no es cabeza estas funciones no se llaman nunca (AC4): 403 `network_scope_required`.

const networkBase = "/api/v1/tramites/network/stats";

/** Query de las rutas `network/stats/*`: rango + hijo opcional. Sin `tenantId` (lo decide el JWT). */
export interface NetworkStatsParams {
  /** BUG #12588 — opcionales en `/stats/overview`; el resto de rutas de stats sí los exige. */
  from?: string;
  to?: string;
  /** Acota a un cliente de la red (puede ser la propia cabeza). Vacío ⇒ toda la red. */
  childTenantId?: string;
}

/** Los clientes que el servidor consultó de verdad (padre + hijos, o solo el hijo elegido). */
export interface NetworkScopeInfo {
  tenantIds: string[];
}

export type NetworkAnalyticsOverviewResponse = AnalyticsOverviewResponse & { scope: NetworkScopeInfo };
export type NetworkMonthlyTrendResponse = MonthlyTrendResponse & { scope: NetworkScopeInfo };
export type NetworkTopProducersResponse = TopProducersResponse & { scope: NetworkScopeInfo };

/** GET /tramites/network/stats/overview — `AnalyticsOverviewResponse` del universo de la red. */
export function fetchNetworkAnalyticsOverview(
  params: NetworkStatsParams,
  signal?: AbortSignal,
): Promise<NetworkAnalyticsOverviewResponse> {
  return apiFetch<NetworkAnalyticsOverviewResponse>(`${networkBase}/overview`, {
    query: {
      from: params.from || undefined,
      to: params.to || undefined,
      childTenantId: params.childTenantId,
    },
    signal,
  });
}

/** GET /tramites/network/stats/monthly-trend — tendencia mensual del universo de la red. */
export function fetchNetworkMonthlyTrend(
  params: NetworkStatsParams,
  signal?: AbortSignal,
): Promise<NetworkMonthlyTrendResponse> {
  return apiFetch<NetworkMonthlyTrendResponse>(`${networkBase}/monthly-trend`, {
    query: { from: params.from, to: params.to, childTenantId: params.childTenantId },
    signal,
  });
}

/** GET /tramites/network/stats/productivity/top — ranking de radicadores de la red. */
export function fetchNetworkTopProducers(
  params: NetworkStatsParams & { limit?: number },
  signal?: AbortSignal,
): Promise<NetworkTopProducersResponse> {
  return apiFetch<NetworkTopProducersResponse>(`${networkBase}/productivity/top`, {
    query: { from: params.from, to: params.to, limit: params.limit, childTenantId: params.childTenantId },
    signal,
  });
}
