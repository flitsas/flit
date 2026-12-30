// HU #15307 (Feature #15285, Épica #15203) — cotización de un trámite de compañía: leer la vigente y cotizar.
// Contrato: contrato-f3-f4.md §4 con sus enmiendas, y contrato-f5-f7.md §1 y §3.2 (simulación).
import type { AplicaCobro, TipoValorCobro } from "./admin-ot-tarifario";
import { request, tenantHeader, TramitesApiError } from "./tramites-client";

export interface RubroCotizacion {
  /** `organism`, `retention`, `flit_service`, `soat` o `fines`. */
  concept: string;
  group: "procedure_cost" | "enable_procedure";
  status: "calculated" | "unavailable" | "not_applicable";
  /** Pesos enteros. `null` si no está calculado; nunca se muestra como cero. */
  amountCop: number | null;
  label: string;
  reasonCode: string | null;
  warning: string | null;
  source: string;
}

export interface ClaseCotizacion {
  id: string;
  code: string;
  name: string;
}

export interface MatrizCotizacion {
  classes: ClaseCotizacion[];
  rows: {
    procedureTypeId: string;
    name: string;
    /** Las celdas sin tarifa no llegan. */
    cells: { classId: string; totalCop: number; used: boolean }[];
  }[];
}

export interface CobroInformado {
  concept: string;
  applies: AplicaCobro;
  proceduresText: string | null;
  valueType: TipoValorCobro;
  amountCop: number | null;
  /** Fracción del avalúo: `0.01` es 1 %. */
  rate: number | null;
}

export type OrigenComparendo = "vehicle" | "buyer" | "seller";

export interface FuenteComparendos {
  kind: OrigenComparendo;
  /** `not_requested` solo llega en la simulación. */
  status: "answered" | "failed" | "not_applicable" | "not_requested";
  reasonCode: string | null;
  /** `null`, no 0, si la fuente falló o no se consultó. */
  count: number | null;
  amountCop: number | null;
}

export interface Comparendo {
  number: string | null;
  amountCop: number | null;
  sourceKind: OrigenComparendo;
}

export interface ConciliacionVigente {
  id: string;
  invoiceAmountCop: number;
  quotedOrganismAmountCop: number;
  /** Factura menos rubro organismo: positivo si la factura cobró más. */
  differenceCop: number;
  reconciledAt: string;
  isComparable: boolean;
}

/** Lo que comparten la cotización de un trámite y la simulación. */
export interface ResultadoCotizacion {
  quotedAt?: string;
  simulatedAt?: string;
  tariffYear: number | null;
  totalCop: number;
  transitOffice: { id: string; name: string } | null;
  runtClass: string | null;
  canonicalClass: ClaseCotizacion | null;
  saleCop: number | null;
  appraisalCop: number | null;
  saleBelowAppraisal: boolean;
  taxOrSemaforizacionNotice: boolean;
  hasFines: boolean;
  lines: RubroCotizacion[];
  organismBreakdown: { concept: string; amountCop: number | null }[];
  matrix: MatrizCotizacion | null;
  additionalCharges: CobroInformado[];
  finesSources: FuenteComparendos[];
  /** La simulación no lo trae (CG-4). */
  fines?: Comparendo[];
  reconciliation?: ConciliacionVigente | null;
}

export interface QuoteDto extends ResultadoCotizacion {
  id: string;
  procedureInstanceId: string;
  quotedAt: string;
  frozenAt: string | null;
  canRequote: boolean;
  fines: Comparendo[];
  reconciliation: ConciliacionVigente | null;
}

export interface QuoteSimulationDto extends Omit<ResultadoCotizacion, "fines" | "reconciliation"> {
  simulatedAt: string;
  procedureType: { id: string; name: string };
  company: { id: string; name: string };
}

const ruta = (instanceId: string) => `/api/v1/tramites/instances/${encodeURIComponent(instanceId)}/quote`;

/** El servidor respondió, con su código, que el trámite existe y nunca se cotizó. Un 404 distinto es un error (CG-5). */
const esSinCotizacion = (err: unknown): boolean =>
  err instanceof TramitesApiError && err.status === 404 && err.problem?.error === "cotizacion_no_encontrada";

/** Cotización vigente, o `null` si el trámite nunca se cotizó. No consulta proveedores. */
export async function leerCotizacion(
  instanceId: string,
  { tenantId, signal }: { tenantId?: string; signal?: AbortSignal } = {},
): Promise<QuoteDto | null> {
  try {
    return await request<QuoteDto>(ruta(instanceId), { headers: tenantHeader(tenantId), signal });
  } catch (err) {
    if (esSinCotizacion(err)) return null;
    throw err;
  }
}

/**
 * Cotiza o recotiza. `currentQuoteId` es el id de la vigente que ve el usuario, o `null` si no hay.
 * Sin reintento automático: cada intento paga consultas a RUNT, Fasecolda y comparendos.
 */
export function cotizarTramite(instanceId: string, currentQuoteId: string | null, tenantId?: string): Promise<QuoteDto> {
  return request<QuoteDto>(ruta(instanceId), {
    method: "POST",
    headers: tenantHeader(tenantId),
    body: JSON.stringify({ currentQuoteId }),
  });
}
