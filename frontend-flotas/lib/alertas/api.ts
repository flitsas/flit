import { apiFetch } from "@/lib/api";

export interface ConfiguracionAlertas {
  habilitada: boolean;
  correos: string[];
  ultimoEnvio: string | null;
  avisoDias: number;
}

export const cargarAlertas = (signal?: AbortSignal) => apiFetch<ConfiguracionAlertas>("/alertas", { signal });

export const guardarAlertas = (habilitada: boolean, correos: string[]) =>
  apiFetch<ConfiguracionAlertas>("/alertas", { method: "PUT", body: { habilitada, correos } });

/** Parte el texto del formulario en correos (coma, punto y coma o salto de línea), sin vacíos. */
export const correosDeTexto = (texto: string): string[] =>
  texto.split(/[\s,;]+/).map((c) => c.trim()).filter((c) => c.length > 0);
