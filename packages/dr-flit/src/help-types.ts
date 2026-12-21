/** Tarjeta del manual que pinta el chat (cita del LLM, búsqueda o artículo de contexto). */
export interface DrFlitHelpResult {
  slug: string;
  title: string;
  audience: string;
  summary: string;
  href: string;
  /** Fuente que respalda el artículo (norma en PDF): se ofrece como enlace aparte. */
  sourceHref?: string;
  sourceLabel?: string;
  /** Es la norma que avala la plataforma: la tarjeta lo destaca. */
  primarySource?: boolean;
}
