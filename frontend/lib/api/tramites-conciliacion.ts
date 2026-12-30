// HU #15313 (Feature #15287, Épica #15203) — conciliación de la factura del organismo. Contrato: contrato-f5-f7.md §4.1.
// Solo Super Admin: quien consulta lee la vigente en `reconciliation` de la cotización.
import type { ConciliacionVigente } from "./tramites-cotizacion";
import { request, tenantHeader } from "./tramites-client";

export interface ReconciliationItemDto extends ConciliacionVigente {
  quoteId: string;
  isCurrent: boolean;
  /** `null` si no se encuentra el usuario. */
  reconciledByName: string | null;
}

export interface ReconciliationHistoryDto {
  procedureInstanceId: string;
  /** Decide el servidor si se puede registrar una factura. */
  canReconcile: boolean;
  /** `conciliacion_solo_aprobado`, `cotizacion_ausente` u `organismo_no_disponible`. */
  blockedReason: string | null;
  /** Cotización vigente; `null` si el trámite no tiene. */
  quote: { id: string; quotedAt: string; organismAmountCop: number | null } | null;
  /** La más reciente primero, máximo 100. */
  items: ReconciliationItemDto[];
}

export interface RegistroFactura {
  /** Cotización y conciliación vigentes que ve el usuario: si cambiaron, el servidor responde 409. */
  quoteId: string;
  currentReconciliationId: string | null;
  invoiceAmountCop: number;
}

const ruta = (instanceId: string) =>
  `/api/v1/tramites/instances/${encodeURIComponent(instanceId)}/quote/reconciliations`;

export function leerConciliaciones(instanceId: string, tenantId?: string): Promise<ReconciliationHistoryDto> {
  return request<ReconciliationHistoryDto>(ruta(instanceId), { headers: tenantHeader(tenantId) });
}

/** Registra la factura del organismo y devuelve el historial completo. Sin reintento automático. */
export function registrarFactura(
  instanceId: string,
  registro: RegistroFactura,
  tenantId?: string,
): Promise<ReconciliationHistoryDto> {
  return request<ReconciliationHistoryDto>(ruta(instanceId), {
    method: "POST",
    headers: tenantHeader(tenantId),
    body: JSON.stringify(registro),
  });
}
