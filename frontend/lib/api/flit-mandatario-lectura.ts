// HU #15266 — vistas de solo lectura del Mandatario de FLIT (compañía y organismo de tránsito).
import type { MandateSigner } from "@/lib/api/admin-mandate-signers";
import { apiFetch } from "@/lib/api/client";

export interface FlitFirmante {
  status: "resolved" | "selection_required" | "none" | "not_applicable";
  fullName: string | null;
  isFlit: boolean;
}

export interface FlitOficinaLectura {
  transitOfficeId: string;
  transitOfficeName: string;
  assignmentMode: string;
  signer: FlitFirmante;
}

export interface FlitAsignacionCompania {
  fullName: string;
  identityStatus: MandateSigner["identityStatus"] | null;
  identityApproved: boolean;
  offices: FlitOficinaLectura[];
}

export interface FlitCompaniaDelOrganismo {
  companyTenantId: string;
  companyName: string;
  fullName: string;
  identityStatus: MandateSigner["identityStatus"] | null;
  identityApproved: boolean;
  assignmentMode: string;
  signer: FlitFirmante;
}

export async function fetchAsignacionFlitDeCompania(
  tenantId: string,
  signal?: AbortSignal,
): Promise<FlitAsignacionCompania | null> {
  const result = await apiFetch<{ assignment: FlitAsignacionCompania | null }>(
    `/api/v1/admin/companies/${tenantId}/mandate-signers/flit`,
    { signal },
  );
  return result?.assignment ?? null;
}

export async function fetchCompaniasFlitDelOrganismo(
  transitOfficeId: string,
  signal?: AbortSignal,
): Promise<FlitCompaniaDelOrganismo[]> {
  const result = await apiFetch<{ items: FlitCompaniaDelOrganismo[] }>(
    `/api/v1/admin/transit-offices/${transitOfficeId}/mandate-signers/flit`,
    { signal },
  );
  return result?.items ?? [];
}
