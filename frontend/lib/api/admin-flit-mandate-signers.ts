// HU #15261 — cliente SuperAdmin del Mandatario de FLIT (ficha única sin organismo).
// Contrato: /api/v1/admin/mandate-signers/flit (HU #15258 y #15259). El documento y el correo son PII (Ley 1581).
import { apiFetch } from "./client";
import type { ValidityKind } from "./admin-mandate-signers";

const base = "/api/v1/admin/mandate-signers/flit";

export type FlitIdentityStatus = "none" | "pending" | "valid" | "expired" | "identity_expired";

export interface FlitMandateSigner {
  id: string;
  isFlit: true;
  fullName: string;
  documentType: string;
  documentNumber?: string | null;
  email?: string | null;
  validityKind: ValidityKind;
  validFrom?: string | null;
  validTo?: string | null;
  isActive: boolean;
  identityStatus: FlitIdentityStatus;
  identityValidUntil?: string | null;
}

export interface FlitMandateSignerBody {
  fullName: string;
  documentType: string;
  documentNumber: string;
  email: string;
  signerModel: "natural";
  signatureMethod: "biometria";
  validityKind: ValidityKind;
  validFrom: string | null;
  validTo: string | null;
}

export interface FlitIdentityResend {
  identity: "sent" | "queued";
  identityStatus: FlitIdentityStatus;
  companies: { companyTenantId: string; name: string }[];
}

export async function listFlitMandateSigners(): Promise<FlitMandateSigner[]> {
  const res = await apiFetch<{ data: FlitMandateSigner[] }>(base);
  return res.data;
}

export async function getFlitMandateSigner(id: string): Promise<FlitMandateSigner> {
  const res = await apiFetch<{ data: FlitMandateSigner }>(`${base}/${id}`);
  return res.data;
}

export async function createFlitMandateSigner(body: FlitMandateSignerBody): Promise<FlitMandateSigner> {
  const res = await apiFetch<{ data: FlitMandateSigner }>(base, { method: "POST", body });
  return res.data;
}

export async function updateFlitMandateSigner(
  id: string,
  body: FlitMandateSignerBody,
): Promise<FlitMandateSigner> {
  const res = await apiFetch<{ data: FlitMandateSigner }>(`${base}/${id}`, { method: "PUT", body });
  return res.data;
}

export async function inactivateFlitMandateSigner(id: string): Promise<void> {
  await apiFetch<void>(`${base}/${id}/inactivate`, { method: "POST" });
}

export async function reactivateFlitMandateSigner(id: string): Promise<void> {
  await apiFetch<void>(`${base}/${id}/reactivate`, { method: "POST" });
}

export function resendFlitMandateSignerIdentity(id: string): Promise<FlitIdentityResend> {
  return apiFetch<FlitIdentityResend>(`${base}/${id}/identity-validation/resend`, { method: "POST" });
}

// HU #15265 — compañías en las que firma el Mandatario de FLIT (contrato de la HU #15263).

export interface FlitAssignedCompany {
  companyTenantId: string;
  name: string;
  assignedAt: string;
}

export interface FlitPreviewSigner {
  status: "resolved" | "selection_required" | "none" | "not_applicable";
  mandateSignerId?: string | null;
  fullName?: string | null;
  isFlit: boolean;
}

export interface FlitAssignmentOffice {
  transitOfficeId: string;
  transitOfficeName: string;
  assignmentMode: "signer" | "institutional" | "open";
  /** `false` en institucional o abierto: no se reemplazan. */
  replaced: boolean;
  current: FlitPreviewSigner;
  next: FlitPreviewSigner;
}

export interface FlitAssignmentPreview {
  companyTenantId: string;
  companyName: string;
  mandateSignerId: string;
  operation: "assign" | "replace" | "remove" | "none";
  identityStatus: FlitIdentityStatus;
  identityApproved: boolean;
  replaces?: { mandateSignerId: string; fullName: string } | null;
  warning?: string | null;
  offices: FlitAssignmentOffice[];
  fingerprint: string;
}

const assignments = (id: string) => `${base}/${id}/assignments`;

export async function listFlitAssignments(id: string): Promise<FlitAssignedCompany[]> {
  const res = await apiFetch<{ data: FlitAssignedCompany[] }>(assignments(id));
  return res.data;
}

export async function previewFlitAssignment(
  id: string,
  companyId: string,
  operation: "assign" | "remove",
): Promise<FlitAssignmentPreview> {
  const res = await apiFetch<{ data: FlitAssignmentPreview }>(`${assignments(id)}/${companyId}/preview`, {
    query: { operation },
  });
  return res.data;
}

export async function assignFlitCompany(id: string, companyId: string, previewFingerprint: string): Promise<void> {
  await apiFetch(`${assignments(id)}/${companyId}`, { method: "PUT", body: { previewFingerprint } });
}

export async function removeFlitCompany(id: string, companyId: string, previewFingerprint: string): Promise<void> {
  await apiFetch(`${assignments(id)}/${companyId}`, { method: "DELETE", query: { previewFingerprint } });
}
