/** HU #15261 — textos y reglas de presentación del Mandatario de FLIT. */
import type { FlitIdentityResend, FlitIdentityStatus } from "@/lib/api/admin-flit-mandate-signers";
import { ApiError, ApiValidationError } from "@/lib/api/types";
import { presentarValidacion, type PresentacionValidacion } from "./mandatario-validacion";

/** Como la validación del mandatario de organismo, salvo que aquí una identidad vencida sí se puede reenviar. */
export function presentarValidacionFlit(
  estado: FlitIdentityStatus,
  validaHasta?: string | null,
): PresentacionValidacion {
  const vista = presentarValidacion(estado);
  if (estado === "identity_expired") {
    return { ...vista, detalle: "La identidad aprobada ya no está vigente. Reenvía la validación." };
  }
  const hasta = estado === "valid" && validaHasta ? presentarValidacion(estado, validaHasta).detalle : null;
  return hasta ? { ...vista, detalle: `${vista.detalle} ${hasta}.`.replace(/\.\.$/, ".") } : vista;
}

/** Línea que explica el alcance de la validación; `null` cuando no hay nada que aclarar. */
export function alcanceDeValidacion(estado: FlitIdentityStatus): string | null {
  if (estado === "valid") return "Esa validación vale para las compañías asociadas.";
  if (estado === "pending") return "El enlace es uno solo y vale para las compañías asociadas.";
  return null;
}

export function mensajeReenvioFlit(result: FlitIdentityResend, email: string | null | undefined): string {
  const envio =
    result.identity === "queued"
      ? "No pudimos enviar el enlace ahora. Reintentaremos el envío automáticamente."
      : email
        ? `Enviamos el enlace de validación a ${email}.`
        : "Enviamos el enlace de validación.";
  const nombres = result.companies.map((c) => c.name).join(", ");
  return nombres ? `${envio} Vale para ${nombres}.` : envio;
}

export function codigoDeError(error: unknown): string | undefined {
  return error instanceof ApiError ? (error.body as { code?: string } | null | undefined)?.code : undefined;
}

export const SIN_PLATAFORMA = "No hay una compañía Plataforma (FLIT) activa. Actívala e intenta de nuevo.";

export function mensajeErrorReenvioFlit(error: unknown): string {
  const codigo = codigoDeError(error);
  if (codigo === "identidad_ya_aprobada") return "La identidad ya está aprobada y vigente.";
  if (codigo === "plataforma_sin_compania") return SIN_PLATAFORMA;
  if (error instanceof ApiValidationError) {
    return "Falta el correo del mandatario. Edítalo, escribe el correo, guarda y vuelve a reenviar.";
  }
  if (error instanceof ApiError) {
    if (error.status === 403) return "No tienes permiso para reenviar la validación.";
    if (error.status === 404) return "El mandatario ya no existe o está inactivo. Actualiza la lista.";
    if (error.status === 422) {
      return "Falta el correo del mandatario. Edítalo, escribe el correo, guarda y vuelve a reenviar.";
    }
    if (error.status === 502) return "No pudimos enviar el enlace. Intenta de nuevo en unos minutos.";
  }
  return "No se pudo reenviar la validación. Intenta de nuevo.";
}

/** HU #15263 — qué pasa con los contratos ya generados al cambiar quién representa a una compañía. */
export const AVISO_ACTUALIZA_MANDATOS =
  "Los contratos de mandato de los trámites sin entregar al organismo se actualizan solos con el mandatario que corresponda. Puede tardar unos minutos. Los ya entregados no cambian.";
