// HU #15311 (Feature #15286, Épica #15203) — SuperAdmin: simular la cotización de un trámite sin crearlo.
// Contrato: contrato-f5-f7.md §3 con su Enmienda 1. La placa y los documentos viajan solo en el cuerpo (SG-9).
import { fetchAllCompanies } from "./admin-companies";
import { solicitar } from "./admin-ot-tarifario";
import { SuperadminApiError, superadminClient } from "./superadmin-client";
import type { QuoteSimulationDto } from "./tramites-cotizacion";
import { ApiError, type CompanyListItem } from "./types";
import type { ProcedureTypeSummary } from "./types/procedure-parametrization";

export interface DocumentoSimulacion {
  type: string;
  number: string;
}

export interface SolicitudSimulacion {
  plate: string;
  procedureTypeId: string;
  companyTenantId: string;
  /** Comprador; en los trámites que no son traspaso, el propietario. */
  buyerDocument: DocumentoSimulacion | null;
  /** Estos tres solo se envían en Traspaso. */
  saleCop?: number | null;
  /** `null`: no se sabe. */
  sellerIsNaturalPerson?: boolean | null;
  sellerDocument?: DocumentoSimulacion | null;
}

/** Sin reintento automático: cada intento paga consultas a RUNT, Fasecolda y comparendos. */
export function simularCotizacion(solicitud: SolicitudSimulacion, signal?: AbortSignal): Promise<QuoteSimulationDto> {
  return solicitar<QuoteSimulationDto>("POST", "/api/v1/admin/plataforma/quote-simulations", { json: solicitud, signal });
}

/** Tipos de trámite activos, por nombre. */
export async function listarTiposSimulables(): Promise<ProcedureTypeSummary[]> {
  try {
    const tipos = await superadminClient.listProcedureTypes();
    return tipos.filter((t) => t.isActive).sort((a, b) => a.name.localeCompare(b.name, "es"));
  } catch (err) {
    // El resto de la pantalla reconoce el 403 por `ApiError`.
    throw err instanceof SuperadminApiError ? new ApiError(err.status, err.message, err.body) : err;
  }
}

/** Compañías activas que no son organismos de tránsito, por nombre. */
export async function listarGestorasSimulables(signal?: AbortSignal): Promise<CompanyListItem[]> {
  const companias = await fetchAllCompanies({}, signal);
  return companias
    .filter((c) => c.estadoActivo && !c.isTransitOffice)
    .sort((a, b) => a.razonSocial.localeCompare(b.razonSocial, "es"));
}
