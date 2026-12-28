// Épica #14915: la respuesta del organismo que llega por correo. Tipos de las rutas congeladas en
// services/core-comparendos/.../Modulos/Buzon/ContratoBuzon.cs y textos para la gestora. El cliente nunca ve cómo se
// lee el buzón ni con qué se lee el PDF: solo «Sugerencia automática».
import type { SentidoRespuesta } from "@/lib/dp";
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
  /** Es la respuesta del organismo y nadie la ha registrado: la misma regla de «Respuesta por registrar» y del freno de la insistencia. */
  sinRegistrar: boolean;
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
  /** Cuántos lleva la carta: cada una es un solo candidato, con los datos de uno de sus comparendos. */
  comparendos: number;
}

/** «110…1 y 11 más»: el candidato es la carta entera, no solo el comparendo que se nombra. */
export const comparendosDeCandidato = (c: Pick<CandidatoDp, "numeroComparendo" | "comparendos">) =>
  c.comparendos > 1 ? `${c.numeroComparendo} y ${(c.comparendos - 1).toLocaleString("es-CO")} más en la misma carta` : c.numeroComparendo;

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
  /** El remitente pasó la verificación del correo. Sin verificar, su dominio nunca se aprende. */
  remitenteVerificado: boolean;
  /** Dominio registrable del remitente («sede.x.gov.co» → «x.gov.co»); null si no se pudo leer. */
  dominioRemitente: string | null;
  /** Lo decide la API: «automatico» (oficial y verificado, se aprende solo), «opcional» (la casilla manda) o «no». */
  aprendizajeDominio: "automatico" | "opcional" | "no";
  /** El mensaje dice que un correo no se entregó: al asignarlo se puede confirmar (`confirmaRebote`). */
  rebote: boolean;
}

export const CLASIFICACION_CORREO: Record<string, Etiqueta> = {
  SinClasificar: { texto: "Sin clasificar", tono: "neutral" },
  /** Todo lo que manda un servidor de correo: también los que dicen que no se pudo entregar. */
  AcuseEntrega: { texto: "Aviso del servidor de correo", tono: "neutral" },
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

/** @param rebote Lo dice la API: el aviso es de que un correo no se entregó. */
export function clasificacionCorreo(v: string | null | undefined, rebote = false): Etiqueta {
  if (rebote) return { texto: "Aviso de no entrega", tono: "warning" };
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

/** ¿Se ofrece «Confirmar y registrar respuesta»? Qué correo es la respuesta y si ya se registró lo dice la API; aquí hace falta su PDF. */
export const puedeConfirmarDesdeCorreo = (c: Pick<CorreoOrganismo, "adjuntos" | "sinRegistrar">): boolean => c.adjuntos.length > 0 && c.sinRegistrar;

/** El correo más útil primero: respuesta de fondo, luego en estudio, luego el resto; dentro de cada uno, el más reciente. */
export function ordenarCorreos(correos: CorreoOrganismo[]): CorreoOrganismo[] {
  const peso = (c: CorreoOrganismo) => (c.clasificacion === "RespuestaFondo" ? 0 : c.clasificacion === "EnEstudio" ? 1 : 2);
  return [...correos].sort((a, b) => peso(a) - peso(b) || b.recibidoEn.localeCompare(a.recibidoEn));
}

/** Cuerpo de `POST /comparendos/{id}/dp/respuesta-desde-correo` (`PedidoRespuestaDesdeCorreo`). */
export function pedidoRespuestaDesdeCorreo(correoId: string, archivoId: string, radicadoOt: string, fecha: string, sentido: SentidoRespuesta) {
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
