import { apiFetch } from "./client";
import { ApiError } from "./types";

/**
 * HU #14771 / #14772 y #14925 (Épica #14791) — SuperAdmin → Plataforma → Asistente DR. FLIT, un interruptor por producto
 * (contrato §2: `GET/PUT /api/v1/admin/plataforma/dr-flit/productos`).
 */
const RUTA_PRODUCTOS = "/api/v1/admin/plataforma/dr-flit/productos";
const UI_RUTA = "/api/v1/dr-flit/ui";

/** Códigos de producto de la suite con DR. FLIT (`DrFlitProductCode` de `@flit/dr-flit/contracts`). */
export type DrFlitProducto = "tramites" | "comparendos" | "diagnostico" | "flotas" | "impuestos" | "iruc" | "plataforma";

export type DrFlitProductoSettings = {
  producto: string;
  uiEnabled: boolean;
  /** null: el producto aún no tiene fila (apagado); el PUT con null la crea. */
  rowVersion: number | null;
  updatedAt: string | null;
  updatedBy: string | null;
};

export type DrFlitUiVisibility = { uiEnabled: boolean };

/** Nombre visible y orden de los productos en la pantalla. Un código que no esté aquí se muestra tal cual, al final. */
export const DR_FLIT_PRODUCTOS: { codigo: DrFlitProducto; nombre: string }[] = [
  { codigo: "tramites", nombre: "Trámites" },
  { codigo: "comparendos", nombre: "Comparendos" },
  { codigo: "diagnostico", nombre: "Diagnóstico" },
  { codigo: "flotas", nombre: "Flotas" },
  { codigo: "impuestos", nombre: "Impuestos" },
  { codigo: "iruc", nombre: "IRUC" },
  { codigo: "plataforma", nombre: "Inicio (Hub)" },
];

export function getDrFlitProductos(signal?: AbortSignal) {
  return apiFetch<DrFlitProductoSettings[]>(RUTA_PRODUCTOS, { signal });
}

export function putDrFlitProducto(
  producto: string,
  body: { uiEnabled: boolean; rowVersion: number | null },
  signal?: AbortSignal,
) {
  return apiFetch<DrFlitProductoSettings>(`${RUTA_PRODUCTOS}/${encodeURIComponent(producto)}`, {
    method: "PUT",
    body,
    signal,
  });
}

/** Lectura para el Shell de Trámites (cualquier autenticado). */
export function getDrFlitUiVisibility(signal?: AbortSignal) {
  return apiFetch<DrFlitUiVisibility>(UI_RUTA, { signal });
}

export function interpretarErrorDrFlitSettings(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.status === 403) return "Solo el SuperAdmin puede cambiar esta configuración.";
    if (err.status === 409) return "Otro administrador cambió el valor. Ya ves el valor actual: inténtalo de nuevo.";
    if (err.status === 401) return "Sesión expirada. Vuelve a iniciar sesión.";
    return err.message || "No se pudo guardar la configuración.";
  }
  return "No se pudo guardar la configuración.";
}
