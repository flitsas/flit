/**
 * Textos de la «Gestión» de Trámites en DR. FLIT. Salieron del núcleo (Épica #14791): el paquete solo pinta
 * lo que estas capacidades le dan. Mismas palabras de siempre para el usuario.
 */
import { COPY } from "@/lib/copy/copy-catalog";

/** Búsquedas de Trámites (cada una es una capacidad; «cliente» tiene dos ramas). */
export type DrFlitIntentId = "placa" | "vin" | "tramite" | "cliente";

export type DrFlitClientBranch = "tramites" | "validaciones";

export interface DrFlitIntent {
  id: DrFlitIntentId;
  label: string;
  valueLabel: string;
  /** Pregunta específica; sin ella, la genérica del paquete («Indícame el valor de …»). */
  prompt?: string;
}

// HU-E — las palabras del menú salen del catálogo canónico OT↔Gestor (HU #12693): «Placa», «VIN»,
// «Trámite», «Radicado». «Cliente» no está homologado en el catálogo y se escribe aquí.
export const DR_FLIT_GESTION_INTENTS: readonly DrFlitIntent[] = [
  { id: "placa", label: `Buscar por ${COPY.A02Placa.toLowerCase()}`, valueLabel: COPY.A02Placa.toLowerCase() },
  { id: "vin", label: `Buscar por ${COPY.A02Vin}`, valueLabel: COPY.A02Vin },
  {
    id: "tramite",
    label: `Buscar por ${COPY.A03.toLowerCase()}`,
    valueLabel: COPY.B15.toLowerCase(),
    prompt:
      "Indícame el número de radicado del trámite (por ejemplo FT1-0000012 o solo 12). También acepto el ID del trámite.",
  },
  { id: "cliente", label: "Buscar por cliente", valueLabel: "cliente (documento o nombre)" },
] as const;

export function getIntentById(id: DrFlitIntentId): DrFlitIntent | undefined {
  return DR_FLIT_GESTION_INTENTS.find((i) => i.id === id);
}

export const DR_FLIT_CLIENT_BRANCHES: readonly { id: DrFlitClientBranch; label: string }[] = [
  { id: "tramites", label: "Ver trámites" },
  { id: "validaciones", label: "Ver validación de identidad" },
] as const;

export function queryLabelForIntent(intent: DrFlitIntentId | null): string {
  if (intent === "placa") return "placa";
  if (intent === "vin") return "VIN";
  if (intent === "tramite") return "radicado";
  if (intent === "cliente") return "cliente";
  return "búsqueda";
}

export function buildClientBranchPrompt(cliente: string): string {
  return `¿Qué deseas consultar para **${cliente.trim()}**?`;
}

export function buildTramitesIntro(
  queryLabel: string,
  queryValue: string,
  count: number,
  /** Universo que cumple el criterio; si supera `count`, se dice cuántos se muestran. */
  total: number = count,
): string {
  if (count === 0) {
    return `No encontré trámites asociados a **${queryLabel}** \`${queryValue.trim()}\`.`;
  }
  const universo = Math.max(total, count);
  const n = universo === 1 ? "1 trámite" : `${universo} trámites`;
  const base = `Encontré **${n}** asociado(s) a **${queryLabel}** \`${queryValue.trim()}\`.`;
  if (universo > count) {
    return `${base} Te muestro los ${count} más recientes.`;
  }
  return base;
}

export function buildValidacionesIntro(cliente: string, count: number): string {
  if (count === 0) {
    return `No encontré validaciones de identidad para **${cliente.trim()}**. Puedes abrir el módulo Validaciones para revisar.`;
  }
  const n = count === 1 ? "1 validación" : `${count} validaciones`;
  return `Encontré **${n}** de identidad para **${cliente.trim()}**.`;
}

/**
 * HU-C — atajo al módulo «Historial por placa» (HU #12194/#12196) con la placa ya consultada.
 * Misma forma canónica que el módulo (sin espacios, mayúscula); el servidor la repite.
 */
export function buildHistorialPlacaHref(placa: string): string {
  const canon = placa.replace(/\s+/g, "").toUpperCase();
  return `/?m=historial-placa&placa=${encodeURIComponent(canon)}`;
}

export function buildValidacionesHref(cliente: string): string {
  return `/?m=validaciones&q=${encodeURIComponent(cliente)}`;
}

/** Placeholder del compositor en Trámites: un ejemplo dice qué preguntar. */
export const DR_FLIT_TRAMITES_COMPOSER_EXAMPLE = "Ej.: ¿cómo creo un traspaso?";

/** Normativa — la fuente principal: la norma que habilita y regula lo que FLIT hace. */
export function buildNormativaIntro(): string {
  return "La **Resolución 20233040017145 de 2023** del Ministerio de Transporte es la norma que habilita los trámites virtuales ante los organismos de tránsito y fija sus requisitos: es la fuente principal que respalda a FLIT. Abre el resumen por temas o el texto completo en PDF.";
}

export function buildHelpValuePrompt(): string {
  return "Cuéntame qué necesitas. Por ejemplo: «cómo creo un trámite», «documentos de matrícula» o «preasignación de placas».";
}

export const DR_FLIT_MANUAL_HOME_HREF = "/manual";

/** Opción «Normativa» del menú de Ayuda (se pinta antes de cargar el manual). */
export const DR_FLIT_NORMATIVA_MENU = {
  label: "Normativa",
  description: "La resolución que avala los trámites virtuales",
} as const;
