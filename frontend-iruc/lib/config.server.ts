// Configuración leída en el SERVIDOR al atender cada petición: la misma imagen corre en DEV, QA y PDN, así que nada
// de esto se hornea en el build ni lleva prefijo NEXT_PUBLIC_.
import "server-only";

export interface IrucConfig {
  /** Gateway que atiende /api/v1/* (red interna en los servidores). */
  apiOrigin: string;
  /** Clave compartida con el gateway para el sello del dominio. Vacía: no se envía. */
  internalApiKey: string | undefined;
  /** Hub de la suite: «Ir a mis productos» y el menú de productos. */
  hubUrl: string;
  /** Trámites: Ayuda y Cambiar contraseña de la barra viven allí. */
  tramitesUrl: string;
}

/** URLs públicas de la guía de integración. Runtime primero; NEXT_PUBLIC_ queda para el arranque local. */
export function irucUrlsPublicas(env: NodeJS.ProcessEnv = process.env): { api: string; identidad: string } {
  return {
    api: trimSlash(env.IRUC_API_EXTERNA_URL || env.NEXT_PUBLIC_IRUC_API_EXTERNA_URL || ""),
    identidad: trimSlash(env.IRUC_IDENTIDAD_URL || env.NEXT_PUBLIC_IRUC_IDENTIDAD_URL || env.FLIT_HUB_URL || ""),
  };
}

export function irucConfig(env: NodeJS.ProcessEnv = process.env): IrucConfig {
  return {
    apiOrigin: trimSlash(env.CORE_API_ORIGIN || "http://localhost:4002"),
    internalApiKey: env.FLIT_INTERNAL_API_KEY || undefined,
    hubUrl: trimSlash(env.FLIT_HUB_URL || "http://127.0.0.1:4022"),
    tramitesUrl: trimSlash(env.TRAMITES_URL || "http://127.0.0.1:3000"),
  };
}

function trimSlash(url: string): string {
  return url.replace(/\/+$/, "");
}
