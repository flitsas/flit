// Lógica pura del derecho de petición (HU #13491, §7.3) y del envío masivo (§6.17). La API vuelve a validar todo.
import type { Etiqueta } from "@/lib/etiquetas";
import type { DetalleComparendo } from "@/lib/tipos";
import { bogotaClock, type XlsxSheet } from "@/lib/xlsx";

export interface TipologiaComparendo {
  id: string;
  codigo: string;
  nombre: string;
  descripcionJuridica: string;
  estadosLegalesPermitidos: string[];
  permiteMasivo: boolean;
  procede: boolean;
}

export interface Bloqueo {
  codigo: string;
  mensaje: string;
}

/** Las que proceden primero (por el estado legal de hoy), luego por código. */
export function ordenarTipologias<T extends { codigo: string; procede: boolean }>(lista: T[]): T[] {
  return [...lista].sort((a, b) => Number(b.procede) - Number(a.procede) || a.codigo.localeCompare(b.codigo));
}

/** Lo que una persona puede registrar. «SinFondo»: el organismo contestó sin resolver lo pedido, así que se sigue esperando. */
export type SentidoRespuesta = "Favorable" | "Desfavorable" | "SinFondo";

export const SENTIDOS_RESPUESTA: readonly { valor: SentidoRespuesta; texto: string }[] = [
  { valor: "Favorable", texto: "Favorable" },
  { valor: "Desfavorable", texto: "Desfavorable" },
  { valor: "SinFondo", texto: "Sin respuesta de fondo" },
];

export const esSentidoRespuesta = (v: string | null | undefined): v is SentidoRespuesta => SENTIDOS_RESPUESTA.some((s) => s.valor === v);

export interface FormRespuestaDp {
  radicadoOt: string;
  fecha: string;
  sentido: SentidoRespuesta | "";
  archivo: File | null;
}

/**
 * `radicacion` y `hoy` en aaaa-mm-dd. `pdfDelCorreo`: la respuesta viene de un correo del organismo y su PDF ya está
 * guardado (Épica #14915), así que no se pide archivo.
 */
export function erroresRespuestaDp(f: FormRespuestaDp, radicacion: string | null, hoy: string, pdfDelCorreo = false): string[] {
  const errores: string[] = [];
  const radicado = f.radicadoOt.trim();
  if (!radicado || radicado.length > 60) errores.push("Escribe el radicado de la respuesta del organismo (hasta 60 caracteres).");
  if (!f.sentido) errores.push("Elige el sentido de la respuesta.");
  if (!f.fecha) errores.push("Escribe la fecha de la respuesta.");
  else if (f.fecha > hoy || (radicacion && f.fecha < radicacion.slice(0, 10))) errores.push("La fecha debe estar entre la radicación y hoy.");
  if (pdfDelCorreo) return errores;
  if (!f.archivo) errores.push("Adjunta el PDF de la respuesta del organismo.");
  else if (f.archivo.type !== "application/pdf") errores.push("La respuesta debe ser un PDF.");
  return errores;
}

type DpDelDetalle = NonNullable<DetalleComparendo["dp"]>;

/**
 * El derecho de petición se gestiona en la ficha de su carta: va con otros comparendos o se armó con argumentos. Los de antes
 * también tienen carta, de un comparendo y con tipología: esos se siguen gestionando desde el detalle.
 */
export const seGestionaEnLaCarta = (dp: DpDelDetalle): boolean => !!dp.carta && (dp.carta.total > 1 || !dp.tipologia || dp.estado === "PorRadicar");

/** Con quién va en la carta. null = va solo. */
export function acompanantesDeCarta(dp: DpDelDetalle): string | null {
  const otros = (dp.carta?.total ?? 1) - 1;
  if (otros < 1) return null;
  return otros === 1 ? "Va con otro comparendo" : `Va con otros ${otros.toLocaleString("es-CO")} comparendos`;
}

/** Venció el plazo y el organismo no ha respondido de fondo: se insiste desde la carta, también en las de un solo comparendo. */
export const venceSinRespuesta = (dp: DpDelDetalle, hoy: string): boolean =>
  dp.estado === "Enviado" && (!dp.respuesta || dp.respuesta.sentido === SENTIDO_SIN_FONDO) && !!dp.carta?.limiteVigente && dp.carta.limiteVigente < hoy;

/** Desde cuándo pudo responder el organismo. La insistencia corre la fecha de radicación, pero se responde desde la carta. */
export const respuestaDesde = (dp: DpDelDetalle): string | null => (dp.carta?.insistencias ? null : dp.fechaRadicacion);

/** Cuerpo multipart de POST /comparendos/{id}/dp/respuesta. */
export function armarRespuestaDp(f: FormRespuestaDp): FormData {
  const form = new FormData();
  form.append("radicadoOt", f.radicadoOt.trim());
  form.append("fecha", f.fecha);
  form.append("sentido", f.sentido);
  if (f.archivo) form.append("archivo", f.archivo);
  return form;
}

export const ESTADO_LOTE: Record<string, Etiqueta> = {
  EnCurso: { texto: "En curso", tono: "info" },
  Completado: { texto: "Completado", tono: "success" },
  CompletadoConErrores: { texto: "Con errores", tono: "warning" },
};

export const ESTADO_ITEM_LOTE: Record<string, Etiqueta> = {
  Pendiente: { texto: "Pendiente", tono: "neutral" },
  Enviado: { texto: "Enviado", tono: "success" },
  Omitido: { texto: "Omitido", tono: "warning" },
  Fallido: { texto: "Falló", tono: "danger" },
};

/** Avance del lote en porcentaje: lo ya resuelto (enviado, omitido o fallido) sobre el total. */
export function avanceLote(l: { total: number; enviados: number; omitidos: number; fallidos: number }): number {
  if (l.total <= 0) return 100;
  return Math.min(100, Math.round(((l.enviados + l.omitidos + l.fallidos) / l.total) * 100));
}

export interface LoteResumen {
  estado: string;
  total: number;
  enviados: number;
  omitidos: number;
  fallidos: number;
  creadoEn: string;
  terminadoEn: string | null;
  items: { numero: string | null; estado: string; radicado: string | null; motivo: string | null }[];
}

/**
 * Hoja con el resumen de un envío masivo (§7.3.2): un comparendo por fila con su resultado, y los totales del lote como
 * nota al pie para que viajen dentro del archivo que se reenvía.
 */
export function hojaLote(l: LoteResumen): XlsxSheet {
  const texto = (mapa: Record<string, Etiqueta>, v: string) => mapa[v]?.texto ?? v;
  return {
    name: "Envío masivo DP",
    columns: [
      { header: "Comparendo", width: 26 },
      { header: "Resultado", width: 16 },
      { header: "Radicado", width: 24 },
      { header: "Motivo", width: 60 },
    ],
    rows: l.items.map((i) => [i.numero, texto(ESTADO_ITEM_LOTE, i.estado), i.radicado, i.motivo]),
    notes: [
      `Lote ${texto(ESTADO_LOTE, l.estado).toLowerCase()}: ${l.enviados} enviados, ${l.omitidos} omitidos y ${l.fallidos} fallidos de ${l.total}.`,
      `Creado ${fechaHora(l.creadoEn)}${l.terminadoEn ? `; terminado ${fechaHora(l.terminadoEn)}` : ""} (hora de Colombia).`,
    ],
  };
}

function fechaHora(iso: string): string {
  const d = bogotaClock(iso);
  if (!d) return iso;
  const dos = (n: number | undefined) => String(n ?? 0).padStart(2, "0");
  return `${dos(d.day)}/${dos(d.month)}/${d.year} ${dos(d.hour)}:${dos(d.minute)}`;
}

// ---------- Frente 2: favorable por confirmar (éxito honesto) ----------

export const ORIGEN_AUTOMATICO = "AutomaticaDesaparicion";
export const SENTIDO_POR_CONFIRMAR = "FavorablePorConfirmar";
export const SENTIDO_SIN_FONDO: SentidoRespuesta = "SinFondo";

/** Lo mínimo del detalle que necesita el panel del DP (subconjunto de `DetalleComparendo`). */
export interface DetalleParaDp {
  dp: {
    estado: string;
    respuesta: { sentido: string; origen: string | null; respuestaFecha: string | null; confirmadaEn?: string | null; confirmacionMotivo?: string | null; confirmadaPorSistema?: boolean } | null;
    puedeRegistrarRespuesta?: boolean;
    puedeAnularRespuesta?: boolean;
    puedeAnularConfirmacion?: boolean;
    verificacionPagoAl?: string | null;
  } | null;
  pago: { fechaPago: string } | null;
  fuentes: { ausenteDesde: string | null }[];
}

export interface VistaRespuestaDp {
  /** La respuesta la puso el sistema porque el comparendo dejó de aparecer (por confirmar o confirmada). */
  automatica: boolean;
  porConfirmar: boolean;
  /** Contestó sin resolver lo pedido: no cierra nada y admite otra respuesta. */
  sinFondo: boolean;
  /** Distintivo de la fila «Estado» y de la tarjeta del Resumen; null = usar el estado del DP tal cual. */
  estado: Etiqueta | null;
  origen: string;
  /** Solo para las automáticas: qué sabemos del pago y de cuándo es el dato. */
  verificacionPago: string | null;
  seConfirma: string | null;
}

/** La fecha en que dejó de aparecer: la de la respuesta automática o, si no viene, la ausencia más reciente. */
function fechaDesaparicion(d: DetalleParaDp, fmt: (v: string | null | undefined) => string): string | null {
  const r = d.dp?.respuesta?.respuestaFecha;
  if (r) return fmt(r);
  const ausencias = d.fuentes.map((f) => f.ausenteDesde).filter((v): v is string => !!v).sort();
  return ausencias.length ? fmt(ausencias[ausencias.length - 1]) : null;
}

/** Textos del panel «Respuesta del organismo» (prototipo §4). Sin nombres de proveedores. */
export function vistaRespuestaDp(d: DetalleParaDp, fmt: (v: string | null | undefined) => string): VistaRespuestaDp | null {
  const r = d.dp?.respuesta;
  if (!d.dp || !r) return null;
  const automatica = r.origen === ORIGEN_AUTOMATICO;
  const porConfirmar = r.sentido === SENTIDO_POR_CONFIRMAR;
  const fecha = fechaDesaparicion(d, fmt);
  const desaparecio = fecha ? `El comparendo dejó de aparecer en la fuente el ${fecha}` : "El comparendo dejó de aparecer en la fuente";
  let origen = "Registrada por un usuario";
  if (automatica && porConfirmar) origen = desaparecio;
  else if (automatica && r.confirmadaEn) {
    const quien = r.confirmadaPorSistema === false ? "Confirmado por un usuario" : r.confirmadaPorSistema ? "Confirmado por el sistema" : "Confirmado";
    origen = `${quien} el ${fmt(r.confirmadaEn)}${r.confirmacionMotivo ? `: ${r.confirmacionMotivo}` : ""}`;
  }
  else if (automatica) origen = `Automática: ${desaparecio.charAt(0).toLowerCase()}${desaparecio.slice(1)}`;
  const al = d.dp.verificacionPagoAl ? ` · información al ${fmt(d.dp.verificacionPagoAl)}` : "";
  return {
    automatica,
    porConfirmar,
    sinFondo: r.sentido === SENTIDO_SIN_FONDO,
    estado: porConfirmar ? { texto: "Por confirmar", tono: "warning" } : null,
    origen,
    verificacionPago: automatica ? `${d.pago ? `Pago registrado el ${fmt(d.pago.fechaPago)}` : "Sin pago registrado"}${al}` : null,
    seConfirma: porConfirmar ? "Cuando lo hayamos revisado 3 veces, siga sin aparecer y no tenga pago" : null,
  };
}

/**
 * ¿Se puede registrar la respuesta del organismo? La API lo dice en `puedeRegistrarRespuesta`; mientras no lo mande,
 * se deduce: DP enviado sin respuesta de fondo, o con una respuesta automática (la que resuelve, si la registró una
 * persona, nunca se reemplaza).
 */
export function puedeRegistrarRespuestaDp(d: DetalleParaDp): boolean {
  const dp = d.dp;
  if (!dp) return false;
  if (typeof dp.puedeRegistrarRespuesta === "boolean") return dp.puedeRegistrarRespuesta;
  if (!dp.respuesta || dp.respuesta.sentido === SENTIDO_SIN_FONDO) return dp.estado === "Enviado";
  return dp.respuesta.origen === ORIGEN_AUTOMATICO;
}
