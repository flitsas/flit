import { apiFetch } from "@/lib/api";

export interface InformeDia7Config {
  habilitada: boolean;
  correos: string[];
  ultimoMesEnviado: string | null;
}

export interface ConfiguracionAlertas {
  habilitada: boolean;
  correos: string[];
  frentes: string[];
  frentesDisponibles: string[];
  ultimoEnvio: string | null;
  avisoDias: number;
  informeDia7?: InformeDia7Config;
}

export const cargarAlertas = (signal?: AbortSignal) => apiFetch<ConfiguracionAlertas>("/alertas", { signal });

export const guardarAlertas = (habilitada: boolean, correos: string[], frentes: string[]) =>
  apiFetch<ConfiguracionAlertas>("/alertas", { method: "PUT", body: { habilitada, correos, frentes } });

export const guardarInformeMensual = (habilitada: boolean, correos: string[]) =>
  apiFetch<InformeDia7Config>("/alertas/informe-mensual", { method: "PUT", body: { habilitada, correos } });

export const ETIQUETA_FRENTE: Record<string, string> = {
  soat: "SOAT",
  rtm: "Revisión técnico-mecánica",
  comparendos: "Comparendos",
  impuesto: "Impuesto vehicular",
};

export interface Aviso { id: string; frente: string; placa: string; severidad: "alta" | "media"; titulo: string; creadoEn: string; leido: boolean }
export interface Bandeja { noLeidos: number; filas: Aviso[] }

export const cargarAvisos = (signal?: AbortSignal) => apiFetch<Bandeja>("/avisos", { signal });
export const marcarAvisosLeidos = (ids?: string[]) => apiFetch<{ marcados: number }>("/avisos/leer", { method: "POST", body: { ids } });

/** Agrega o quita un frente de la lista, sin dejarla vacía. */
export const alternarFrente = (frentes: string[], frente: string): string[] => {
  const siguiente = frentes.includes(frente) ? frentes.filter((f) => f !== frente) : [...frentes, frente];
  return siguiente.length === 0 ? frentes : siguiente;
};

/** Parte el texto del formulario en correos (coma, punto y coma o salto de línea), sin vacíos. */
export const correosDeTexto = (texto: string): string[] =>
  texto.split(/[\s,;]+/).map((c) => c.trim()).filter((c) => c.length > 0);
