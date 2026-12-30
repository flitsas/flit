// Lógica pura de lo que se hace con una carta ya creada (DP 2.0, S4.3): registrar lo que respondió el organismo comparendo por
// comparendo, radicarla a mano y descartarla. La API vuelve a validar todo.
import { textoComparendos } from "@/lib/armarCarta";
import type { DatosRadicacion, MedioRadicacion, RenglonCarta, RespuestaRenglon } from "@/lib/cartasDp";
import { esperaRespuesta } from "@/lib/cartasVista";
import { esSentidoRespuesta, type SentidoRespuesta } from "@/lib/dp";

/** Admite respuesta: el que espera y el que FLIT dio por favorable porque dejó de aparecer. La que registró una persona no se reemplaza. */
export const admiteRespuesta = (r: Pick<RenglonCarta, "estado" | "sentido" | "respuestaAutomatica">) => esperaRespuesta(r) || r.respuestaAutomatica;

/** Lo marcado por comparendo. Lo que no está aquí sigue esperando: nada se da por contestado sin que alguien lo diga. */
export type Marcas = Readonly<Record<string, SentidoRespuesta>>;

export function marcar(marcas: Marcas, comparendoIds: string[], sentido: SentidoRespuesta | null): Marcas {
  const nuevas = { ...marcas };
  for (const id of comparendoIds) {
    if (sentido) nuevas[id] = sentido;
    else delete nuevas[id];
  }
  return nuevas;
}

export interface BusquedaRenglones {
  encontrados: RenglonCarta[];
  /** De una lista: los que no están entre `renglones`. */
  faltan: string[];
  /** De una lista: el final de más de un comparendo. No se sabe de cuál habla, así que no se encuentra ninguno. */
  repetidos: string[];
}

const soloLetrasYDigitos = (t: string) => t.toUpperCase().replace(/[^A-Z0-9]/g, "");

/**
 * Busca una parte de un número o de una placa, o la lista que manda el organismo, pegada completa. En una lista cada uno debe ser la placa
 * o el número completos, o el final del número (desde 6 dígitos): lo encontrado se marca de una vez, también lo que no se ve.
 * `carta` son todos los comparendos de la carta: el final puede ser el de uno que ya tiene respuesta.
 */
export function buscarRenglones(renglones: RenglonCarta[], texto: string, carta: RenglonCarta[] = renglones): BusquedaRenglones {
  const partes = [...new Set(texto.toUpperCase().split(/[\s,;]+/).filter(Boolean))];
  if (partes.length === 0) return { encontrados: renglones, faltan: [], repetidos: [] };
  if (partes.length === 1)
    return { encontrados: renglones.filter((r) => r.numero.toUpperCase().includes(partes[0]) || !!r.placa?.toUpperCase().includes(partes[0])), faltan: [], repetidos: [] };

  // «123 y 456», «comparendo N.º 123»: lo que no tiene dígitos no es un número ni una placa.
  const claves = [...new Set(partes.map(soloLetrasYDigitos).filter((p) => /\d/.test(p)))];
  const [ids, faltan, repetidos] = [new Set<string>(), claves.length === 0 ? partes : ([] as string[]), [] as string[]];
  for (const clave of claves) {
    const exactos = carta.filter((r) => soloLetrasYDigitos(r.numero) === clave || (!!r.placa && soloLetrasYDigitos(r.placa) === clave));
    const suyos = exactos.length > 0 || !/^\d{6,}$/.test(clave) ? exactos : carta.filter((r) => soloLetrasYDigitos(r.numero).endsWith(clave));
    if (exactos.length === 0 && suyos.length > 1) repetidos.push(clave);
    else if (!suyos.some((r) => renglones.includes(r))) faltan.push(clave);
    else for (const r of suyos) ids.add(r.comparendoId);
  }
  return { encontrados: renglones.filter((r) => ids.has(r.comparendoId)), faltan, repetidos };
}

export function respuestasMarcadas(renglones: RenglonCarta[], marcas: Marcas): RespuestaRenglon[] {
  return renglones.flatMap((r) => (marcas[r.comparendoId] ? [{ comparendoId: r.comparendoId, sentido: marcas[r.comparendoId] }] : []));
}

/** «2 favorables y 1 sin respuesta de fondo. Los otros 9 quedan como están.» Entre esos puede haber uno por confirmar, que no espera. */
export function resumenMarcas(renglones: RenglonCarta[], marcas: Marcas): string {
  const respuestas = respuestasMarcadas(renglones, marcas);
  if (respuestas.length === 0) return "Todavía no has marcado ningún comparendo.";
  const n = (s: SentidoRespuesta) => respuestas.filter((r) => r.sentido === s).length;
  const partes = [
    n("Favorable") > 0 && `${n("Favorable")} ${n("Favorable") === 1 ? "favorable" : "favorables"}`,
    n("Desfavorable") > 0 && `${n("Desfavorable")} ${n("Desfavorable") === 1 ? "desfavorable" : "desfavorables"}`,
    n("SinFondo") > 0 && `${n("SinFondo")} sin respuesta de fondo`,
  ].filter((x): x is string => !!x);
  const quedan = renglones.length - respuestas.length;
  return `${new Intl.ListFormat("es", { type: "conjunction" }).format(partes)}.${quedan === 0 ? "" : quedan === 1 ? " El otro queda como está." : ` Los otros ${quedan} quedan como están.`}`;
}

/** Con un solo comparendo el sentido llega marcado con la sugerencia del correo; con varios no: el correo no dice de cuál habla. */
export function marcasIniciales(renglones: RenglonCarta[], sugerido: string | null | undefined): Marcas {
  return renglones.length === 1 && esSentidoRespuesta(sugerido) ? { [renglones[0].comparendoId]: sugerido } : {};
}

const RADICADO_MAXIMO = 60;
const PDF = "application/pdf";

export interface FormRespuestaCarta {
  radicadoOt: string;
  fecha: string;
  archivo: File | null;
}

/** Fechas en aaaa-mm-dd. `pdfDelCorreo`: el PDF ya está guardado, no se pide archivo. */
export function erroresRespuestaCarta(f: FormRespuestaCarta, marcadas: number, desde: string | null, hoy: string, pdfDelCorreo: boolean): string[] {
  const errores: string[] = [];
  const radicado = f.radicadoOt.trim();
  if (!radicado || radicado.length > RADICADO_MAXIMO) errores.push(`Escribe el radicado de la respuesta (hasta ${RADICADO_MAXIMO} caracteres).`);
  if (!f.fecha) errores.push("Escribe la fecha de la respuesta.");
  else if (f.fecha > hoy || (desde && f.fecha < desde)) errores.push("La fecha debe estar entre la de envío de la carta y hoy.");
  if (!pdfDelCorreo) {
    if (!f.archivo) errores.push("Adjunta el PDF de la respuesta.");
    else if (f.archivo.type !== PDF) errores.push("La respuesta debe ser un PDF.");
  }
  if (marcadas === 0) errores.push("Marca qué respondió de al menos un comparendo.");
  return errores;
}

// ── Radicar a mano ────────────────────────────────────────────────────────────────────────────────────────────────────

export const MEDIOS_A_MANO: readonly MedioRadicacion[] = ["Portal", "Presencial", "CorreoCertificado"];

export const medioInicial = (canal: string): MedioRadicacion => MEDIOS_A_MANO.find((m) => m === canal) ?? "Portal";

export const SOPORTE_ACCEPT = "application/pdf,image/png,image/jpeg";

/** `desde`: el día en que FLIT armó el PDF; antes no se pudo radicar. */
export function erroresRadicacion(d: DatosRadicacion, desde: string, hoy: string): string[] {
  const errores: string[] = [];
  const radicado = d.radicadoOrganismo.trim();
  if (!radicado || radicado.length > RADICADO_MAXIMO) errores.push(`Escribe el número de radicado que dio el organismo (hasta ${RADICADO_MAXIMO} caracteres).`);
  if (!d.fecha) errores.push("Escribe la fecha en que la radicaste.");
  else if (d.fecha > hoy || d.fecha < desde) errores.push("La fecha debe estar entre el día en que se armó el PDF y hoy.");
  if (!d.soporte) errores.push("Adjunta la constancia de la radicación.");
  else if (!SOPORTE_ACCEPT.split(",").includes(d.soporte.type)) errores.push("La constancia debe ser un PDF o una imagen (PNG o JPG).");
  return errores;
}

// ── Insistir ──────────────────────────────────────────────────────────────────────────────────────────────────────────

/** Va después de la fecha en que venció. El mismo día no hay días que contar. */
export const haceHabiles = (n: number) => (n <= 0 ? "" : `, hace ${n.toLocaleString("es-CO")} ${n === 1 ? "día hábil" : "días hábiles"}`);

// ── Descartar ─────────────────────────────────────────────────────────────────────────────────────────────────────────

export const MOTIVO_MAXIMO = 200;

/** Solo la que nunca llegó al organismo. */
export const seDescarta = (estado: string) => estado === "EnvioFallido" || estado === "PorRadicar";

export const textoQuedanLibres = (total: number) => (total === 1 ? "Su comparendo queda libre" : `Sus ${textoComparendos(total)} quedan libres`);
