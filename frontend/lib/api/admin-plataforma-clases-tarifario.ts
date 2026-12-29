// HU #15291 / #15289 — SuperAdmin: catálogo canónico de clases de tarifario y mapeos RUNT / organismo.
// Contrato: contracts/openapi/core-api.v1.yaml (VehicleTariffClass, RuntVehicleClassMap, TransitOfficeVehicleClassMap).
import { apiFetch } from "./client";
import { ApiError } from "./types";

const CLASES = "/api/v1/admin/plataforma/vehicle-tariff-classes";
const RUNT = "/api/v1/admin/plataforma/runt-vehicle-class-maps";

export interface VehicleTariffClass {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

export interface CreateVehicleTariffClassRequest {
  code: string;
  name: string;
}

export interface UpdateVehicleTariffClassRequest {
  name?: string;
  isActive?: boolean;
}

export interface RuntVehicleClassMap {
  id: string;
  runtClassNormalized: string;
  vehicleTariffClassId: string;
  vehicleTariffClassCode: string;
  isActive: boolean;
}

export interface RuntVehicleClassMapRequest {
  runtClass: string;
  vehicleTariffClassId: string;
  isActive?: boolean;
}

export interface TransitOfficeVehicleClassMap {
  id: string;
  transitOfficeId: string;
  otClassNormalized: string;
  vehicleTariffClassId: string;
  vehicleTariffClassCode: string;
  isActive: boolean;
}

export interface TransitOfficeVehicleClassMapRequest {
  otClass: string;
  vehicleTariffClassId: string;
  isActive?: boolean;
}

export function listVehicleTariffClasses(signal?: AbortSignal): Promise<VehicleTariffClass[]> {
  return apiFetch<VehicleTariffClass[]>(CLASES, { method: "GET", signal });
}

export function createVehicleTariffClass(body: CreateVehicleTariffClassRequest): Promise<VehicleTariffClass> {
  return apiFetch<VehicleTariffClass>(CLASES, { method: "POST", body });
}

export function patchVehicleTariffClass(
  id: string,
  body: UpdateVehicleTariffClassRequest,
): Promise<VehicleTariffClass> {
  return apiFetch<VehicleTariffClass>(`${CLASES}/${encodeURIComponent(id)}`, { method: "PATCH", body });
}

export function listRuntVehicleClassMaps(signal?: AbortSignal): Promise<RuntVehicleClassMap[]> {
  return apiFetch<RuntVehicleClassMap[]>(RUNT, { method: "GET", signal });
}

export function upsertRuntVehicleClassMaps(
  body: RuntVehicleClassMapRequest[],
): Promise<RuntVehicleClassMap[]> {
  return apiFetch<RuntVehicleClassMap[]>(RUNT, { method: "PUT", body });
}

export function listTransitOfficeVehicleClassMaps(
  id: string,
  signal?: AbortSignal,
): Promise<TransitOfficeVehicleClassMap[]> {
  return apiFetch<TransitOfficeVehicleClassMap[]>(
    `/api/v1/admin/transit-offices/${encodeURIComponent(id)}/vehicle-class-maps`,
    { method: "GET", signal },
  );
}

export function upsertTransitOfficeVehicleClassMaps(
  id: string,
  body: TransitOfficeVehicleClassMapRequest[],
): Promise<TransitOfficeVehicleClassMap[]> {
  return apiFetch<TransitOfficeVehicleClassMap[]>(
    `/api/v1/admin/transit-offices/${encodeURIComponent(id)}/vehicle-class-maps`,
    { method: "PUT", body },
  );
}

export function mensajeErrorClasesTarifario(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.status === 403) return "No tienes permiso para guardar este cambio.";
    const cuerpo = (err.body && typeof err.body === "object" ? err.body : {}) as Record<string, unknown>;
    const codigo = typeof cuerpo.error === "string" ? cuerpo.error : err.message;
    if (codigo === "codigo_duplicado" || codigo === "mapa_duplicado") {
      return "Ya existe un registro con esa clave.";
    }
    if (codigo === "codigo_obligatorio") return "El código es obligatorio.";
    if (codigo === "nombre_obligatorio") return "El nombre es obligatorio.";
    if (codigo === "codigo_invalido") return "El código no es válido.";
    if (typeof cuerpo.message === "string" && cuerpo.message.trim()) return cuerpo.message;
    if (err.message && err.message !== codigo) return err.message;
  }
  return "No se pudo completar la solicitud. Inténtalo de nuevo.";
}
