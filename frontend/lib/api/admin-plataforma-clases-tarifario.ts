// HU #15291 / #15289 — SuperAdmin: catálogo canónico de clases de tarifario y mapeos RUNT / organismo.
// Contrato: contracts/openapi/core-api.v1.yaml (VehicleTariffClass, RuntVehicleClassMap, TransitOfficeVehicleClassMap).
import { apiFetch } from "./client";
import { ApiError, ApiValidationError } from "./types";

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
  /** Omitido = activa. */
  isActive?: boolean;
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
  /** Omitido: cambia solo `isActive` del mapeo existente y conserva su clase. */
  vehicleTariffClassId?: string;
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
  /** Omitido: cambia solo `isActive` del mapeo existente y conserva su clase. */
  vehicleTariffClassId?: string;
  isActive?: boolean;
}

/**
 * `apiFetch` convierte todo 422 sin `detail` en un `ApiValidationError` vacío y se pierde el código. Estas rutas responden
 * `{ error: "<codigo>" }`: se lee de una copia de la respuesta y se relanza como `ApiError`, igual que un 404 o un 409.
 */
async function escribir<T>(path: string, method: "POST" | "PATCH" | "PUT", body: unknown): Promise<T> {
  let copia: Response | undefined;
  try {
    return await apiFetch<T>(path, {
      method,
      body,
      onResponse: (r) => {
        if (r.status === 422) copia = r.clone();
      },
    });
  } catch (err) {
    if (err instanceof ApiValidationError && copia) {
      const data = (await copia.json().catch(() => null)) as { error?: unknown } | null;
      if (typeof data?.error === "string") throw new ApiError(422, data.error, data);
    }
    throw err;
  }
}

export function listVehicleTariffClasses(signal?: AbortSignal): Promise<VehicleTariffClass[]> {
  return apiFetch<VehicleTariffClass[]>(CLASES, { method: "GET", signal });
}

export function createVehicleTariffClass(body: CreateVehicleTariffClassRequest): Promise<VehicleTariffClass> {
  return escribir<VehicleTariffClass>(CLASES, "POST", body);
}

export function patchVehicleTariffClass(
  id: string,
  body: UpdateVehicleTariffClassRequest,
): Promise<VehicleTariffClass> {
  return escribir<VehicleTariffClass>(`${CLASES}/${encodeURIComponent(id)}`, "PATCH", body);
}

export function listRuntVehicleClassMaps(signal?: AbortSignal): Promise<RuntVehicleClassMap[]> {
  return apiFetch<RuntVehicleClassMap[]>(RUNT, { method: "GET", signal });
}

export function upsertRuntVehicleClassMaps(
  body: RuntVehicleClassMapRequest[],
): Promise<RuntVehicleClassMap[]> {
  return escribir<RuntVehicleClassMap[]>(RUNT, "PUT", body);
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
  return escribir<TransitOfficeVehicleClassMap[]>(
    `/api/v1/admin/transit-offices/${encodeURIComponent(id)}/vehicle-class-maps`,
    "PUT",
    body,
  );
}

/** El servidor rechazó el cambio porque la clase canónica está inactiva: el catálogo en pantalla quedó viejo. */
export function esClaseInactiva(err: unknown): boolean {
  return err instanceof ApiError && (err.body as { error?: unknown } | null | undefined)?.error === "clase_inactiva";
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
    if (codigo === "nombre_invalido") return "Usa máximo 80 caracteres, sin tabulaciones ni saltos de línea.";
    if (codigo === "clase_runt_invalida") {
      return "La clase RUNT admite máximo 80 caracteres, sin tabulaciones ni saltos de línea.";
    }
    if (codigo === "clase_ot_invalida") {
      return "La etiqueta del organismo admite máximo 80 caracteres, sin tabulaciones ni saltos de línea.";
    }
    if (codigo === "limite_mapeos") return "Puedes guardar hasta 500 equivalencias por vez.";
    if (codigo === "mapa_vacio") return "No hay equivalencias para guardar.";
    if (codigo === "clase_inactiva") {
      return "La clase canónica está inactiva. Elige una clase activa o reactívala en «Clases canónicas».";
    }
    if (codigo === "mapa_no_encontrado") {
      return "Este mapeo ya no existe. Recarga la página para ver la lista vigente.";
    }
    if (codigo === "estado_obligatorio") return "Indica si el mapeo queda activo o inactivo.";
    if (codigo === "actor_requerido") {
      return "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.";
    }
    if (typeof cuerpo.message === "string" && cuerpo.message.trim()) return cuerpo.message;
    if (err.message && err.message !== codigo) return err.message;
  }
  return "No se pudo completar la solicitud. Inténtalo de nuevo.";
}
