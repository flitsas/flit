// Cliente de Plataforma → Lectura OCR de la carga masiva (Épica #14676, Feature #15008, HU #15010).
// Contrato: `/api/v1/admin/platform/carga-documentos-ocr` en contracts/openapi/core-api.v1.yaml.
import { apiFetch } from "./client";
import { ApiError } from "./types";

const base = "/api/v1/admin/platform/carga-documentos-ocr";

/** Máximo de caracteres del motivo (el backend valida de 1 a 500). */
export const CARGA_OCR_MOTIVO_MAX = 500;
/** Rango permitido del tamaño del zip, en MB. */
export const CARGA_OCR_ZIP_MIN_MB = 20;
export const CARGA_OCR_ZIP_MAX_MB = 1024;

export interface CargaDocumentosOcrSettings {
  /** `true` = la carga masiva lee cada archivo con OCR (valor inicial). */
  habilitado: boolean;
  maxZipMb: number;
  motivo: string | null;
  actualizadoPorNombre: string | null;
  actualizadoEn: string | null;
}

export interface SaveCargaDocumentosOcrInput {
  habilitado?: boolean | null;
  maxZipMb?: number | null;
  motivo: string;
}

export async function getCargaDocumentosOcr(signal?: AbortSignal): Promise<CargaDocumentosOcrSettings> {
  return apiFetch<CargaDocumentosOcrSettings>(base, { signal });
}

export async function putCargaDocumentosOcr(input: SaveCargaDocumentosOcrInput): Promise<CargaDocumentosOcrSettings> {
  return apiFetch<CargaDocumentosOcrSettings>(base, { method: "PUT", body: input });
}

/** Mensaje exacto del 400 (errors.motivo|maxZipMb|habilitado) o el del error; si no, el de respaldo. */
export function cargaDocumentosOcrErrorMessage(err: unknown, fallback: string): string {
  if (err instanceof ApiError && err.status === 400) {
    const errors = (err.body as { errors?: Record<string, unknown> } | undefined)?.errors;
    if (errors && typeof errors === "object") {
      const mensajes = Object.values(errors)
        .flatMap((v) => (Array.isArray(v) ? v : [v]))
        .filter((m): m is string => typeof m === "string" && m.trim() !== "");
      if (mensajes.length > 0) return mensajes.join(" ");
    }
  }
  return err instanceof Error && err.message.trim() ? err.message : fallback;
}
