// Cliente tipado de la API admin de compañías (HU #10194). Una función por
// endpoint del contrato (`contracts/openapi/core-api.v1.yaml`).
import { apiFetch } from "./client";
import { obtenerArchivo } from "./download";
import { ApiError } from "./types";
import type {
  AuditLogPageResponse,
  BlockingCriterion,
  CompaniesIndexParams,
  CompanyChildListItem,
  CompanyListItem,
  CompanyPagedResult,
  ConsultationRestrictionKind,
  CreateCompanyRequest,
  OtBlockingPolicy,
  OtConsultationRestriction,
  OtPrendaDocumentPolicy,
  TenantSettings,
  TenantSettingsUpdate,
  TransitBlocksResponse,
  TransitGrantsResponse,
  TransitOffice,
  UpdateCompanyRequest,
  WhitelistAddResponse,
  WhitelistEntry,
} from "./types";

import { companyScopedPath } from "./company-scoped-path";

const base = "/api/v1/admin/companies";

function companyResourcePath(
  tenantId: string,
  suffix: string,
  networkHeadId?: string | null,
): string {
  return companyScopedPath(tenantId, suffix, networkHeadId);
}

function childToCompanyListItem(
  child: CompanyChildListItem,
  parentTenantId: string,
): CompanyListItem {
  return {
    id: child.id,
    nit: child.nit,
    razonSocial: child.razonSocial,
    code: child.code,
    tenantType: child.tenantType,
    isTransitOffice: false,
    parentTenantId,
    estadoActivo: child.estadoActivo,
    fechaCreacion: child.fechaVinculacion,
    rowVersion: child.rowVersion,
  };
}

/** GET /index — listado paginado con filtros server-side (AC1). */
export function fetchCompaniesIndex(
  params: CompaniesIndexParams = {},
  signal?: AbortSignal,
): Promise<CompanyPagedResult> {
  return apiFetch<CompanyPagedResult>(`${base}/index`, { query: { ...params }, signal });
}

/**
 * Trae TODAS las compañías que cumplan `params`, paginando internamente hasta agotar
 * `totalCount`. El backend clampa `pageSize` a `ListCompaniesHandler.MaxPageSize` (100) sin
 * avisar, así que un selector que pide una sola página grande (200, 500…) igual se queda con
 * las primeras 100 más recientes por `created_at` — un tenant antiguo (p. ej. el sembrado en
 * desarrollo) queda invisible sin importar qué se busque. Los selectores de compañía deben
 * ofrecer el catálogo completo, no una ventana de las más recientes.
 */
export async function fetchAllCompanies(
  params: Omit<CompaniesIndexParams, "page" | "pageSize"> = {},
  signal?: AbortSignal,
): Promise<CompanyListItem[]> {
  const pageSize = 100;
  const first = await fetchCompaniesIndex({ ...params, page: 1, pageSize }, signal);
  const items = [...first.data];
  const totalPages = Math.ceil(first.totalCount / pageSize);
  for (let page = 2; page <= totalPages; page++) {
    const next = await fetchCompaniesIndex({ ...params, page, pageSize }, signal);
    items.push(...next.data);
  }
  return items;
}

/**
 * GET /{tenantId} — identidad de la compañía (HU #11062), para rotular la consola de configuración.
 * Devuelve `null` si no existe: la pantalla sigue usable sin el encabezado en vez de romperse.
 */
export async function fetchCompany(
  tenantId: string,
  signal?: AbortSignal,
  networkHeadId?: string | null,
): Promise<CompanyListItem | null> {
  try {
    if (networkHeadId) {
      const child = await apiFetch<CompanyChildListItem>(
        `${base}/${networkHeadId}/children/${tenantId}`,
        { signal },
      );
      return childToCompanyListItem(child, networkHeadId);
    }
    return await apiFetch<CompanyListItem>(`${base}/${tenantId}`, { signal });
  } catch {
    return null;
  }
}

/** POST /api/v1/admin/companies — alta de compañía. Lanza ApiValidationError en 422. */
export function createCompany(body: CreateCompanyRequest): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(base, { method: "POST", body });
}

/**
 * PUT /{tenantId} — edición de compañía (#10118). Actualiza razón social, NIT, tipo y
 * estado (el código es inmutable). Lanza ApiValidationError en 422 y ApiError 404 si el
 * tenant no existe.
 */
export function updateCompany(
  tenantId: string,
  body: UpdateCompanyRequest,
): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${tenantId}`, { method: "PUT", body });
}

/**
 * PUT /{tenantId}/status — activa/desactiva la compañía (#10118). Devuelve la compañía
 * con su estado actualizado. Lanza ApiError 404 si el tenant no existe.
 */
export function setCompanyStatus(tenantId: string, estadoActivo: boolean): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${tenantId}/status`, {
    method: "PUT",
    body: { estadoActivo },
  });
}

/**
 * GET /{tenantId}/settings — configuración operativa actual (AC2). Devuelve `null`
 * en 404 (compañía aún sin configurar): el caller muestra el formulario en blanco.
 */
export async function fetchTenantSettings(
  tenantId: string,
  signal?: AbortSignal,
  networkHeadId?: string | null,
): Promise<TenantSettings | null> {
  try {
    return await apiFetch<TenantSettings>(companyResourcePath(tenantId, "/settings", networkHeadId), {
      signal,
    });
  } catch (error) {
    if (error instanceof ApiError && error.status === 404) {
      return null;
    }
    throw error;
  }
}

/** PUT /{tenantId}/settings — guardado atómico (AC2). Lanza ApiValidationError en 422. */
export function updateTenantSettings(
  tenantId: string,
  body: TenantSettingsUpdate,
  networkHeadId?: string | null,
): Promise<TenantSettings> {
  return apiFetch<TenantSettings>(companyResourcePath(tenantId, "/settings", networkHeadId), {
    method: "PUT",
    body,
  });
}

/** GET /{tenantId}/whitelist — correos exentos (AC3). */
export function fetchWhitelist(
  tenantId: string,
  signal?: AbortSignal,
  networkHeadId?: string | null,
): Promise<WhitelistEntry[]> {
  return apiFetch<WhitelistEntry[]>(companyResourcePath(tenantId, "/whitelist", networkHeadId), {
    signal,
  });
}

/** POST /{tenantId}/whitelist — alta masiva (AC3). Lanza ApiValidationError en 422. */
export function addWhitelistEmails(
  tenantId: string,
  emails: string[],
  reason?: string,
  networkHeadId?: string | null,
): Promise<WhitelistAddResponse> {
  return apiFetch<WhitelistAddResponse>(companyResourcePath(tenantId, "/whitelist", networkHeadId), {
    method: "POST",
    body: { emails, reason },
  });
}

/** GET /api/v1/admin/transit-offices — catálogo OT, con búsqueda opcional (AC4). */
export function fetchTransitOffices(search?: string, signal?: AbortSignal): Promise<TransitOffice[]> {
  return apiFetch<TransitOffice[]>("/api/v1/admin/transit-offices", { query: { search }, signal });
}

/** GET /{tenantId}/transit-grants — ids de OT habilitados (AC4). */
export function fetchTransitGrants(tenantId: string, signal?: AbortSignal): Promise<TransitGrantsResponse> {
  return apiFetch<TransitGrantsResponse>(`${base}/${tenantId}/transit-grants`, { signal });
}

/** POST /{tenantId}/transit-grants — habilita un OT (AC4, idempotente). */
export function addTransitGrant(tenantId: string, transitOfficeId: string): Promise<void> {
  return apiFetch<void>(`${base}/${tenantId}/transit-grants`, {
    method: "POST",
    body: { transitOfficeId },
  });
}

/** DELETE /{tenantId}/transit-grants/{transitOfficeId} — deshabilita un OT (AC4). */
export function removeTransitGrant(tenantId: string, transitOfficeId: string): Promise<void> {
  return apiFetch<void>(`${base}/${tenantId}/transit-grants/${transitOfficeId}`, {
    method: "DELETE",
  });
}

/** GET /{tenantId}/transit-blocks — OT bloqueados en cabeza Marca Blanca (HU #12408). */
export function fetchTransitBlocks(
  tenantId: string,
  signal?: AbortSignal,
): Promise<TransitBlocksResponse> {
  return apiFetch<TransitBlocksResponse>(`${base}/${tenantId}/transit-blocks`, { signal });
}

/** POST /{tenantId}/transit-blocks — bloquea un OT (HU #12408, idempotente). */
export function addTransitBlock(tenantId: string, transitOfficeId: string): Promise<void> {
  return apiFetch<void>(`${base}/${tenantId}/transit-blocks`, {
    method: "POST",
    body: { transitOfficeId },
  });
}

/** DELETE /{tenantId}/transit-blocks/{transitOfficeId} — retira bloqueo (HU #12408). */
export function removeTransitBlock(tenantId: string, transitOfficeId: string): Promise<void> {
  return apiFetch<void>(`${base}/${tenantId}/transit-blocks/${transitOfficeId}`, {
    method: "DELETE",
  });
}

/**
 * GET /{tenantId}/ot-consultation-restrictions — restricciones de consulta por OT
 * (HU #10759 AC1/AC5). Tabla dispersa: solo vuelven los pares configurados
 * explícitamente; la ausencia de fila equivale a consulta permitida.
 */
export function fetchOtConsultationRestrictions(
  tenantId: string,
  signal?: AbortSignal,
): Promise<OtConsultationRestriction[]> {
  return apiFetch<OtConsultationRestriction[]>(`${base}/${tenantId}/ot-consultation-restrictions`, {
    signal,
  });
}

/**
 * PUT /{tenantId}/ot-consultation-restrictions/{transitOfficeId}/{kind} — fija el estado
 * deseado de una consulta (HU #10759 AC1–AC4). Idempotente en ambos sentidos (sin 404).
 * Lanza ApiValidationError en 422 si el OT no está habilitado para la compañía.
 */
export function setOtConsultationRestriction(
  tenantId: string,
  transitOfficeId: string,
  kind: ConsultationRestrictionKind,
  enabled: boolean,
): Promise<void> {
  return apiFetch<void>(
    `${base}/${tenantId}/ot-consultation-restrictions/${transitOfficeId}/${kind}`,
    { method: "PUT", body: { enabled } },
  );
}

/**
 * GET /{tenantId}/ot-blocking-policies — políticas de bloqueo de preflight por OT (FEATURE 05).
 * Tabla dispersa: solo vuelven los pares configurados explícitamente; la ausencia de fila
 * equivale al default del criterio.
 */
export function fetchOtBlockingPolicies(
  tenantId: string,
  signal?: AbortSignal,
): Promise<OtBlockingPolicy[]> {
  return apiFetch<OtBlockingPolicy[]>(`${base}/${tenantId}/ot-blocking-policies`, {
    signal,
  });
}

/**
 * PUT /{tenantId}/ot-blocking-policies/{transitOfficeId}/{criterion} — fija si un criterio del
 * preflight bloquea (true) o solo advierte (false) para un OT (FEATURE 05). Idempotente en ambos
 * sentidos. Lanza ApiValidationError en 422 si el OT no está habilitado para la compañía.
 */
export function setOtBlockingPolicy(
  tenantId: string,
  transitOfficeId: string,
  criterion: BlockingCriterion,
  blocks: boolean,
): Promise<void> {
  return apiFetch<void>(
    `${base}/${tenantId}/ot-blocking-policies/${transitOfficeId}/${criterion}`,
    { method: "PUT", body: { blocks } },
  );
}

/** GET — OTs donde el check de prenda opcional está activo (tabla dispersa). */
export function fetchOtPrendaDocumentPolicies(
  tenantId: string,
  signal?: AbortSignal,
): Promise<OtPrendaDocumentPolicy[]> {
  return apiFetch<OtPrendaDocumentPolicy[]>(`${base}/${tenantId}/ot-prenda-document-policies`, {
    signal,
  });
}

/** PUT — documentOptional=true deja de exigir prenda; false vuelve a obligatoria. */
export function setOtPrendaDocumentPolicy(
  tenantId: string,
  transitOfficeId: string,
  documentOptional: boolean,
): Promise<void> {
  return apiFetch<void>(`${base}/${tenantId}/ot-prenda-document-policies/${transitOfficeId}`, {
    method: "PUT",
    body: { documentOptional },
  });
}

/** Filtros por columna del historial (HU #14004/#14005). Fechas `yyyy-MM-dd` (día local Bogotá, inclusivo). */
export interface AuditLogFilters {
  fechaDesde?: string;
  fechaHasta?: string;
  campo?: string;
  valorAnterior?: string;
  operador?: string;
  /** Claves técnicas (coma) cuya etiqueta visible coincide con `campo`; OR con `campo`. */
  campoClaves?: string;
  /** Valores técnicos (coma, p. ej. `true,false`) de la etiqueta visible; OR con `valorAnterior`. */
  valorAnteriorAlternativas?: string;
}

/** GET /{tenantId}/audit-log — historial paginado DESC (AC5), filtrable en servidor (HU #14005). */
export function fetchAuditLog(
  tenantId: string,
  page = 1,
  pageSize = 20,
  signal?: AbortSignal,
  networkHeadId?: string | null,
  filters: AuditLogFilters = {},
): Promise<AuditLogPageResponse> {
  return apiFetch<AuditLogPageResponse>(companyResourcePath(tenantId, "/audit-log", networkHeadId), {
    query: { page, pageSize, ...filters },
    signal,
  });
}

/**
 * Feature B (oleada 2) — PDF del historial de configuración con los MISMOS filtros de servidor que la pantalla (sin
 * paginar). `GET /{tenantId}/audit-log/pdf` o, para una compañía hija, `/{cabeza}/children/{hija}/audit-log/pdf`.
 */
export function descargarAuditLogPdf(
  tenantId: string,
  networkHeadId?: string | null,
  filters: AuditLogFilters = {},
): Promise<{ blob: Blob; filename: string }> {
  return obtenerArchivo(companyResourcePath(tenantId, "/audit-log/pdf", networkHeadId), {
    query: { ...filters },
    fallbackFilename: `auditoria-compania-${tenantId}.pdf`,
  });
}

// ── Jerarquía de clientes (HU #12357, #12356) ───────────────────────────────

/** GET /{headTenantId}/children — listado de clientes hijos de una cabeza. */
export function fetchCompanyChildren(
  headTenantId: string,
  signal?: AbortSignal,
): Promise<CompanyChildListItem[]> {
  return apiFetch<CompanyChildListItem[]>(`${base}/${headTenantId}/children`, { signal });
}

/** POST /{headTenantId}/children — alta de cliente hijo por la cabeza. */
export function createChildCompany(
  headTenantId: string,
  body: CreateCompanyRequest,
): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${headTenantId}/children`, { method: "POST", body });
}

/** PUT /{headTenantId}/children/{childTenantId}/status — activa/desactiva un hijo. */
export function setChildCompanyStatus(
  headTenantId: string,
  childTenantId: string,
  estadoActivo: boolean,
): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${headTenantId}/children/${childTenantId}/status`, {
    method: "PUT",
    body: { estadoActivo },
  });
}

/** HU #14954 / Bug #15093 — POST /{headTenantId}/children/status/bulk. `estadoActivo` false desactiva, true reactiva. */
export function setChildCompaniesStatusBulk(
  headTenantId: string,
  childTenantIds: string[],
  estadoActivo: boolean,
): Promise<CompanyListItem[]> {
  return apiFetch<CompanyListItem[]>(`${base}/${headTenantId}/children/status/bulk`, {
    method: "POST",
    body: { childTenantIds, estadoActivo },
  });
}

/** Desactiva varias hijas de forma atómica. */
export function deactivateChildCompaniesBulk(
  headTenantId: string,
  childTenantIds: string[],
): Promise<CompanyListItem[]> {
  return setChildCompaniesStatusBulk(headTenantId, childTenantIds, false);
}

/** Reactiva varias hijas de forma atómica. Roles y usuarios se conservan. */
export function activateChildCompaniesBulk(
  headTenantId: string,
  childTenantIds: string[],
): Promise<CompanyListItem[]> {
  return setChildCompaniesStatusBulk(headTenantId, childTenantIds, true);
}

/** PUT /{tenantId}/parent — SuperAdmin vincula un cliente existente a una cabeza. */
export function linkCompanyToParent(
  childTenantId: string,
  parentTenantId: string,
): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${childTenantId}/parent`, {
    method: "PUT",
    body: { parentTenantId },
  });
}

/** DELETE /{tenantId}/parent — SuperAdmin desvincula un cliente hijo. */
export function unlinkCompanyFromParent(childTenantId: string): Promise<CompanyListItem> {
  return apiFetch<CompanyListItem>(`${base}/${childTenantId}/parent`, { method: "DELETE" });
}

/** POST …/children/{childTenantId}/invitations — cabeza invita admin del hijo. */
export function inviteChildCompanyUser(
  headTenantId: string,
  childTenantId: string,
  body: { email: string; fullName: string; roleIds: string[] },
): Promise<{ invitationId: string; email: string; emailSent: boolean }> {
  return apiFetch(`${base}/${headTenantId}/children/${childTenantId}/invitations`, {
    method: "POST",
    body,
  });
}

export interface ChildCompanyUserItem {
  userId: string;
  displayName: string;
  email: string;
  roleCode: string;
  roleId: string;
  status: string;
}

/** GET …/children/{childTenantId}/users — usuarios del hijo vistos por la cabeza. */
export async function fetchChildCompanyUsers(
  headTenantId: string,
  childTenantId: string,
  signal?: AbortSignal,
): Promise<ChildCompanyUserItem[]> {
  const result = await apiFetch<{ items: ChildCompanyUserItem[] }>(
    `${base}/${headTenantId}/children/${childTenantId}/users`,
    { signal },
  );
  return result.items ?? [];
}
