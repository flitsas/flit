/**
 * Textos genéricos de DR. FLIT. Lo propio de un producto (las búsquedas de Gestión, la norma, ejemplos)
 * llega por sus capacidades y su manual. Sin capacidades el menú no ofrece Gestión, y los textos tampoco
 * la nombran.
 */
import { DR_FLIT_CHAT_ENABLED } from "./config";

export {
  DR_FLIT_CHAT_ENABLED,
  DR_FLIT_SUPPORT_EMAIL,
  DR_FLIT_SUPPORT_PHONE,
  DR_FLIT_UI_ENABLED,
} from "./config";

export type DrFlitSession = "gestion" | "ayuda";

/** Opciones de la sesión Ayuda. */
export type DrFlitHelpOptionId = "necesito-ayuda" | "normativa" | "soporte";

export interface DrFlitHelpOption {
  id: DrFlitHelpOptionId;
  label: string;
  description?: string;
}

export const DR_FLIT_HELP_OPTIONS: readonly DrFlitHelpOption[] = [
  { id: "necesito-ayuda", label: "Necesito ayuda", description: "Consulta la documentación del sistema" },
  { id: "normativa", label: "Normativa", description: "La norma que respalda la plataforma" },
  { id: "soporte", label: "Soporte", description: "Canales de contacto y radicación de casos" },
] as const;

/** Sin manual (la app no tiene documentación propia): la ayuda es preguntar o registrar un caso. */
export const DR_FLIT_HELP_DESCRIPTION_SIN_MANUAL = "Pregunta tu duda o registra un caso de soporte";
export const DR_FLIT_HELP_PROMPT_SIN_MANUAL =
  "Cuéntame qué necesitas. Si algo no funciona, registra un caso de soporte y el equipo te contactará.";

export function buildSinManualIntro(): string {
  return "No tengo documentación de este producto para buscarlo. Si necesitas ayuda, registra un caso de soporte.";
}

export function buildQuickSinManualIntro(): string {
  return "Ahora mismo no puedo responderte con el asistente. Si necesitas ayuda, registra un caso de soporte.";
}

export function getHelpOptionById(id: DrFlitHelpOptionId): DrFlitHelpOption | undefined {
  return DR_FLIT_HELP_OPTIONS.find((o) => o.id === id);
}

/**
 * Saludo inicial. Un correo no es un nombre (el token a veces no trae nombre): en ese caso se saluda sin
 * nombre. Con el chat con IA activo se invita a escribir la duda con sus palabras; el menú queda de atajo.
 */
export function buildGreeting(
  displayName?: string | null,
  chatEnabled: boolean = DR_FLIT_CHAT_ENABLED,
  hasGestion: boolean = true,
): string {
  const name = displayName?.trim();
  const hello = name && !name.includes("@") ? `Hola ${name}` : "Hola";
  if (!hasGestion) {
    return chatEnabled
      ? `${hello} 👋, soy DR. FLIT. **Escríbeme tu duda con tus palabras** o elige una opción de **Ayuda**: te guío con documentación y soporte.`
      : `${hello} 👋, soy DR. FLIT. En **Ayuda** te guío con documentación y soporte.`;
  }
  return chatEnabled
    ? `${hello} 👋, soy DR. FLIT. **Escríbeme tu duda con tus palabras** o elige una opción: en **Gestión** localizo registros y en **Ayuda** te guío con documentación y soporte.`
    : `${hello} 👋, soy DR. FLIT. En **Gestión** localizo registros; en **Ayuda** te guío con documentación y soporte.`;
}

/** Pregunta por el valor de una capacidad (sin `prompt` propio). */
export function buildValuePrompt(valueLabel: string): string {
  return `Indícame el valor de ${valueLabel} a consultar.`;
}

export const DR_FLIT_DEFAULT_HELP_PROMPT = "Cuéntame qué necesitas.";

/** HU-G — hay artículo para el módulo actual: se ofrece primero, sin cerrar la pregunta libre. */
export function buildContextHelpPrompt(articleTitle: string): string {
  return `Estás en un módulo con documentación: **${articleTitle}**. Ábrelo abajo o cuéntame qué necesitas.`;
}

export function buildSupportIntro(): string {
  return "Estos son nuestros **canales de comunicación**. Si necesitas reportar un incidente o solicitud formal, genera un caso de soporte.";
}

export function buildHelpIntro(query: string, count: number): string {
  if (count === 0) {
    return `No encontré un artículo del manual para «${query.trim()}». Prueba con otras palabras o abre el Centro de Ayuda.`;
  }
  const n = count === 1 ? "1 artículo" : `${count} artículos`;
  return `Encontré **${n}** en la documentación relacionados con tu consulta. Elige uno para abrirlo:`;
}

/**
 * HU #12926 AC2 — el asistente con IA no respondió: se contesta con el buscador del manual y se dice que
 * es una respuesta rápida, para no hacerla pasar por una respuesta del asistente.
 */
export function buildQuickManualIntro(query: string, count: number): string {
  if (count === 0) {
    return `Ahora mismo no puedo responderte con el asistente y no encontré un artículo del manual para «${query.trim()}». Prueba con otras palabras, abre el Centro de Ayuda o usa el menú.`;
  }
  const n = count === 1 ? "1 artículo" : `${count} artículos`;
  return `Ahora mismo no puedo responderte con el asistente. Respuesta rápida del manual: encontré **${n}** relacionados con tu consulta.`;
}

export function buildSearchError(message: string): string {
  return `No pude completar la búsqueda: ${message}`;
}

/** «Gestión o Ayuda» solo si hay Gestión. */
function menuWords(hasGestion: boolean): string {
  return hasGestion ? "de Gestión o Ayuda" : "de Ayuda";
}

export function buildFreeTextHint(hasGestion: boolean = true): string {
  return `Elige una opción ${menuWords(hasGestion)}.`;
}

export function buildBackToMenu(hasGestion: boolean = true): string {
  return `Listo. Elige otra opción ${menuWords(hasGestion)}.`;
}

export function buildCancelSupportCase(hasGestion: boolean = true): string {
  return `Listo, no radiqué ningún caso. Elige otra opción ${menuWords(hasGestion)}.`;
}

export const DR_FLIT_BACK_LABEL = "Volver al menú";

/** Placeholder del compositor cuando se puede preguntar libremente (cada app puede dar su ejemplo). */
export const DR_FLIT_COMPOSER_EXAMPLE = "Escribe tu pregunta";

/** Texto corto del chip de Gestión: «Buscar por placa» → «Placa». */
export function gestionChipLabel(label: string): string {
  const short = label.replace(/^Buscar por\s+/i, "");
  return short.charAt(0).toUpperCase() + short.slice(1);
}

export const DR_FLIT_SESSION_LABEL: Record<DrFlitSession, string> = {
  gestion: "Gestión",
  ayuda: "Ayuda",
};
