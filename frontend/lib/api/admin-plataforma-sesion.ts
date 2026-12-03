import { apiFetch } from "./client";
import { ApiError } from "./types";

/**
 * HU #14835 (Épica #14492) — Plataforma → Sesión: minutos de inactividad y de aviso. Contrato en
 * `contracts/openapi/core-api.v1.yaml` (`AdminPlataformaSesionGet` / `AdminPlataformaSesionPut`, esquema `SessionPolicy`).
 * Solo SuperAdmin. Sin valor guardado el servidor devuelve 60 y 55.
 */

const RUTA = "/api/v1/admin/plataforma/sesion";

export const MINUTOS_CIERRE_POR_DEFECTO = 60;
export const MINUTOS_AVISO_POR_DEFECTO = 55;
/** Tope del servidor (SessionIdlePolicyService.MaxMinutes). */
export const MINUTOS_MAXIMOS = 10080;

export interface PoliticaSesion {
  idleTimeoutMinutes: number;
  warnAfterMinutes: number;
}

export const POLITICA_SESION_POR_DEFECTO: PoliticaSesion = {
  idleTimeoutMinutes: MINUTOS_CIERRE_POR_DEFECTO,
  warnAfterMinutes: MINUTOS_AVISO_POR_DEFECTO,
};

export function getPoliticaSesion(signal?: AbortSignal): Promise<PoliticaSesion | null> {
  return apiFetch<PoliticaSesion | null>(RUTA, { method: "GET", signal });
}

export function putPoliticaSesion(body: PoliticaSesion): Promise<PoliticaSesion> {
  return apiFetch<PoliticaSesion>(RUTA, {
    method: "PUT",
    body: { idleTimeoutMinutes: body.idleTimeoutMinutes, warnAfterMinutes: body.warnAfterMinutes },
  });
}

/** Mensaje del servidor (`message`) para minutos_invalidos / aviso_mayor_o_igual_que_cierre; genérico si no hay. */
export function mensajeErrorSesion(err: unknown): string {
  if (err instanceof ApiError) {
    if (err.status === 403)
      return "Esta pantalla es solo para usuarios con el rol SuperAdmin activo.";
    const cuerpo = (err.body && typeof err.body === "object" ? err.body : {}) as Record<
      string,
      unknown
    >;
    if (cuerpo.error === "aviso_mayor_o_igual_que_cierre") {
      return "Los minutos de aviso deben ser menores que los minutos de inactividad.";
    }
    if (cuerpo.error === "minutos_invalidos") {
      return `Los minutos deben ser enteros positivos (máximo ${MINUTOS_MAXIMOS}).`;
    }
    if (typeof cuerpo.message === "string" && cuerpo.message.trim()) return cuerpo.message;
  }
  return "No se pudo completar la solicitud. Inténtalo de nuevo.";
}
