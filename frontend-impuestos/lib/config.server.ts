// Configuración leída en el SERVIDOR al atender cada petición: la misma imagen corre en DEV, QA y PDN, así que nada
// de esto se hornea en el build ni lleva prefijo NEXT_PUBLIC_.
import "server-only";

export interface ImpuestosConfig {
  /** Gateway que atiende /api/v1/* (red interna en los servidores). */
  apiOrigin: string;
  /** Clave compartida con el gateway para el sello del dominio. Vacía: no se envía. */
  internalApiKey: string | undefined;
  /** Hub de la suite: «Ir a mis productos» y el menú de productos. */
  hubUrl: string;
  /** Trámites: Ayuda y Cambiar contraseña de la barra viven allí. */
  tramitesUrl: string;
  /** C8: visor del RUNT completo. Solo «true» lo enciende (DEV); en QA y PDN queda apagado hasta resolver G-12. */
  visorRunt: boolean;
  /** F9: energía y antigüedad de la flota (atributos del RUNT, ADR-0098). Misma regla que `visorRunt`. */
  atributosFlota: boolean;
}

export function impuestosConfig(env: NodeJS.ProcessEnv = process.env): ImpuestosConfig {
  return {
    apiOrigin: trimSlash(env.CORE_API_ORIGIN || "http://localhost:4002"),
    internalApiKey: env.FLIT_INTERNAL_API_KEY || undefined,
    hubUrl: trimSlash(env.FLIT_HUB_URL || "http://127.0.0.1:4022"),
    tramitesUrl: trimSlash(env.TRAMITES_URL || "http://127.0.0.1:3000"),
    visorRunt: env.IMPUESTOS_VISOR_RUNT === "true",
    atributosFlota: env.IMPUESTOS_ATRIBUTOS_FLOTA === "true",
  };
}

function trimSlash(url: string): string {
  return url.replace(/\/+$/, "");
}
