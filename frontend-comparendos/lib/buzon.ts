// Épica #14915: la respuesta del organismo que llega por correo. Tipos de las rutas congeladas en
// services/core-comparendos/.../Modulos/Buzon/ContratoBuzon.cs y textos para la gestora. El cliente nunca ve cómo se
// lee el buzón ni con qué se lee el PDF: solo «Sugerencia automática».
import type { Etiqueta } from "@/lib/etiquetas";

export interface AdjuntoCorreo {
  archivoId: string;
  nombre: string;
}

/** `CorreoOrganismoDto`: un correo ya asociado al DP del comparendo. */
export interface CorreoOrganismo {
  id: string;
  remitente: string;
  asunto: string;
  recibidoEn: string;
  clasificacion: string;
  metodoAsociacion: string | null;
  /** 0 a 1. */
  confianza: number | null;
  sentidoSugerido: string | null;
  adjuntos: AdjuntoCorreo[];
  /** Texto plano del correo; se muestra tal cual (nunca como HTML). */
  cuerpo: string | null;
}

/** `GET /comparendos/{id}/correos-organismo`. */
export interface CorreosOrganismo {
  ultimaLecturaBuzon: string | null;
  buzonConectado: boolean;
  correos: CorreoOrganismo[];
}

export interface CandidatoDp {
  derechoPeticionId: string;
  comparendoId: string;
  empresa: string;
  radicadoDp: string;
  placa: string | null;
  numeroComparendo: string;
}

/** `GET /buzon/sin-asociar` (solo superadmin). */
export interface CorreoSinAsociar {
  id: string;
  remitente: string;
  asunto: string;
  recibidoEn: string;
  clasificacion: string;
  motivo: string | null;
  candidatos: CandidatoDp[];
  adjuntos: AdjuntoCorreo[];
  cuerpo: string | null;
}

export const CLASIFICACION_CORREO: Record<string, Etiqueta> = {
  SinClasificar: { texto: "Sin clasificar", tono: "neutral" },
  AcuseEntrega: { texto: "Acuse de entrega", tono: "neutral" },
  AcuseRadicacion: { texto: "Acuse de radicación", tono: "info" },
  EnEstudio: { texto: "En estudio", tono: "warning" },
  RespuestaFondo: { texto: "Respuesta de fondo", tono: "info" },
  Otro: { texto: "Otro", tono: "neutral" },
  Ruido: { texto: "No es de un DP", tono: "neutral" },
};

/** Con qué pista se asoció el correo, en palabras de la gestora. */
export const METODO_ASOCIACION: Record<string, string> = {
  RadicadoOrganismo: "Radicado del organismo",
  RadicadoDp: "Radicado de nuestro derecho de petición",
  NumeroComparendo: "Número de comparendo",
  Placa: "Placa",
  DocumentoPeticionario: "Documento del peticionario",
  RemitenteYFecha: "Remitente del organismo y fecha",
  Manual: "Asignado a mano",
};

export function clasificacionCorreo(v: string | null | undefined): Etiqueta {
  return (v && CLASIFICACION_CORREO[v]) || { texto: v || "—", tono: "neutral" };
}

/** «Radicado del organismo · confianza alta». La confianza va en palabras, nunca como porcentaje técnico. */
export function textoAsociacion(metodo: string | null, confianza: number | null): string | null {
  if (!metodo) return null;
  const pista = METODO_ASOCIACION[metodo] ?? metodo;
  if (confianza === null || metodo === "Manual") return pista;
  const nivel = confianza >= 0.85 ? "alta" : confianza >= 0.6 ? "media" : "baja";
  return `${pista} · coincidencia ${nivel}`;
}

/** Solo se confirma con un clic lo que trae un PDF y un sentido sugerido que el formulario acepta. */
export function puedeConfirmarDesdeCorreo(c: CorreoOrganismo): boolean {
  return c.adjuntos.length > 0 && (c.sentidoSugerido === "Favorable" || c.sentidoSugerido === "Desfavorable");
}

/** El correo más útil primero: respuesta de fondo, luego en estudio, luego el resto; dentro de cada uno, el más reciente. */
export function ordenarCorreos(correos: CorreoOrganismo[]): CorreoOrganismo[] {
  const peso = (c: CorreoOrganismo) => (c.clasificacion === "RespuestaFondo" ? 0 : c.clasificacion === "EnEstudio" ? 1 : 2);
  return [...correos].sort((a, b) => peso(a) - peso(b) || b.recibidoEn.localeCompare(a.recibidoEn));
}

/** Cuerpo de `POST /comparendos/{id}/dp/respuesta-desde-correo` (`PedidoRespuestaDesdeCorreo`). */
export function pedidoRespuestaDesdeCorreo(correoId: string, archivoId: string, radicadoOt: string, fecha: string, sentido: "Favorable" | "Desfavorable") {
  return { correoId, archivoId, radicadoOt: radicadoOt.trim(), fecha, sentido };
}

/** `GET /buzon/candidatos?buscar=`: la API exige entre 3 y 60 caracteres (sin contar espacios de los bordes). */
export const BUSQUEDA_MIN = 3;
export const BUSQUEDA_MAX = 60;
export function busquedaCandidatosValida(texto: string): boolean {
  const t = texto.trim();
  return t.length >= BUSQUEDA_MIN && t.length <= BUSQUEDA_MAX;
}

/** Los candidatos del correo primero y luego los encontrados, sin repetir el mismo derecho de petición. */
export function unirCandidatos(delCorreo: CandidatoDp[], encontrados: CandidatoDp[]): CandidatoDp[] {
  const vistos = new Set(delCorreo.map((c) => c.derechoPeticionId));
  return [...delCorreo, ...encontrados.filter((c) => !vistos.has(c.derechoPeticionId))];
}

// ---------- Aprender el dominio del organismo al asignar (s5, PedidoAsignarCorreo.aprenderDominio) ----------
// Copia de AsociadorRespuesta.Dominio / DominiosGenericos / EsDominioPublico (core-comparendos): si cambian allá, cambiar aquí.

/** Proveedores de correo y de internet que dan buzones a cualquiera: nunca se aprenden. */
const DOMINIOS_GENERICOS = new Set([
  "gmail.com", "googlemail.com", "hotmail.com", "hotmail.es", "outlook.com", "outlook.es", "live.com", "live.com.co", "msn.com",
  "yahoo.com", "yahoo.es", "yahoo.com.co", "ymail.com", "icloud.com", "me.com", "mac.com", "aol.com", "protonmail.com", "proton.me",
  "gmx.com", "zoho.com", "mail.com", "yandex.com", "flitsas.com", "flitsas.io",
  "une.net.co", "etb.net.co", "telmex.net.co", "claro.net.co", "emcali.net.co", "epm.net.co", "tigo.com.co", "movistar.com.co",
]);
const SEGUNDO_NIVEL_CO = new Set(["gov", "com", "edu", "org", "net", "mil"]);

/** El dominio registrable del remitente («sede.medellin.gov.co» → «medellin.gov.co»), como lo calcula la API. */
export function dominioRemitente(remitente: string | null | undefined): string | null {
  if (!remitente?.trim()) return null;
  const s = remitente.trim().replace(/^<+|>+$/g, "");
  const arroba = s.lastIndexOf("@");
  if (arroba < 0 || arroba === s.length - 1) return null;
  const partes = s
    .slice(arroba + 1)
    .trim()
    .replace(/[>.]+$/, "")
    .toLowerCase()
    .split(".")
    .filter(Boolean);
  if (partes.length < 2) return null;
  const largo = partes.length >= 3 && partes[partes.length - 1] === "co" && SEGUNDO_NIVEL_CO.has(partes[partes.length - 2]) ? 3 : 2;
  return partes.slice(-Math.min(largo, partes.length)).join(".");
}

/**
 * Qué hace la casilla «Confiar en este dominio»: `no-aplica` sin dominio o con un proveedor genérico (la API nunca lo
 * aprende); `siempre` con un .gov.co (la API lo aprende aunque no se marque); `opcional` en los demás.
 */
export function aprendizajeDominio(dominio: string | null): "no-aplica" | "siempre" | "opcional" {
  if (!dominio || dominio.length > 253 || DOMINIOS_GENERICOS.has(dominio)) return "no-aplica";
  return dominio.endsWith(".gov.co") ? "siempre" : "opcional";
}
