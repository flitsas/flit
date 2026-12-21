/**
 * Extensiones OPCIONALES de los puertos de `contracts.ts` (que no cambian). Una app puede pasar una
 * `DrFlitCapability` o un `DrFlitManualProvider` a secas; estos campos extra solo afinan cómo se ve en el
 * chat (textos del chip y del bot, ramas, manual en sincronía tras cargarlo).
 */
import type { ComponentType, CSSProperties } from "react";
import type { DrFlitCapability, DrFlitManualProvider } from "./contracts";
import type { DrFlitHelpResult } from "./help-types";

export type { DrFlitHelpResult } from "./help-types";

/** Ícono de una opción: mismo contrato que `iconoComo` de `@flit/ui`. */
export type DrFlitIconComponent = ComponentType<{ className?: string; style?: CSSProperties }>;

export interface DrFlitCapabilityBranch {
  id: string;
  label: string;
  icon?: DrFlitIconComponent;
  /** Se ejecuta con los mismos valores que capturó la capacidad padre. */
  capability: DrFlitCapability;
}

export interface DrFlitGestionCapability<TResult = unknown> extends DrFlitCapability<TResult> {
  /** Texto del chip («Placa»). Por defecto, `label` sin «Buscar por». */
  chipLabel?: string;
  /** Pregunta del bot al elegirla. Por defecto «Indícame el valor de {input} a consultar.». */
  prompt?: string;
  /** Lo que el motor puede sugerir en `suggestGestionIntent` (p. ej. "placa"). */
  suggestionKey?: string;
  /** Mensaje del bot con el resultado (markdown corto). */
  describe?(result: TResult, values: Record<string, string>): string;
  /** Tras capturar el valor, pide elegir un camino (en Trámites: «cliente» → trámites o validaciones). */
  branches?: {
    prompt(values: Record<string, string>): string;
    options: DrFlitCapabilityBranch[];
  };
}

/** Manual ya cargado: búsquedas síncronas para la máquina de estados. */
export interface DrFlitManualRuntime {
  /** Ya filtrado por el perfil del usuario (la app sabe su rol). */
  search(query: string, limit: number): DrFlitHelpResult[];
  getBySlug(slug: string): DrFlitHelpResult | null;
  /** HU-G — artículo del módulo donde está el usuario. */
  contextArticle?(routeScope: string | undefined): DrFlitHelpResult | null;
  /** Opción «Normativa» del menú de Ayuda; sin ella no se ofrece. */
  normativa?: { label: string; description: string; intro: string; article: DrFlitHelpResult | null };
  /** Ejemplo de la pregunta tras «Necesito ayuda». */
  helpPrompt?: string;
  /** «Abrir Centro de Ayuda». */
  homeHref: string | null;
}

/** Manual diferido: `load()` trae el catálogo en un chunk aparte la primera vez que se abre el panel. */
export interface DrFlitManualPort extends DrFlitManualProvider {
  load(): Promise<DrFlitManualRuntime>;
  /** Lo que el menú necesita antes de cargar el manual (para que no cambie al llegar el chunk). */
  menu?: { normativa?: { label: string; description: string } };
}

export function isManualPort(manual: DrFlitManualProvider | null | undefined): manual is DrFlitManualPort {
  return typeof (manual as DrFlitManualPort | null | undefined)?.load === "function";
}

const manualLoads = new WeakMap<DrFlitManualPort, Promise<DrFlitManualRuntime>>();

/**
 * Carga el manual una sola vez por puerto (precarga del botón, montaje del panel y Ayuda comparten la misma
 * promesa). Si falla, se olvida para poder reintentar la próxima vez.
 */
export function loadManualOnce(port: DrFlitManualPort): Promise<DrFlitManualRuntime> {
  let pending = manualLoads.get(port);
  if (!pending) {
    pending = port.load();
    manualLoads.set(port, pending);
    pending.catch(() => manualLoads.delete(port));
  }
  return pending;
}

/** Adapta un `DrFlitManualProvider` asíncrono simple: sin búsquedas síncronas, solo lo que devuelve. */
export function manualRuntimeFromRefs(): DrFlitManualRuntime {
  return { search: () => [], getBySlug: () => null, homeHref: null };
}
