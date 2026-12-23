// Lógica pura de la bandeja y la ficha de las cartas (DP 2.0, S4.2): filtros en la URL y qué decirle a la gestora de cada carta.
import type { CartaDetalle, CartaFila, FiltrosCartas, RenglonCarta, ResumenCartas } from "@/lib/cartasDp";
import { ESTADO_CARTA, estadoDp, resultadoDp, type Etiqueta } from "@/lib/etiquetas";
import type { LectorParams } from "@/lib/filtros";
import { formatoFecha } from "@/lib/format/date";
import { textoComparendos } from "@/lib/armarCarta";

const contar = (n: number, uno: string, varios: string) => `${n.toLocaleString("es-CO")} ${n === 1 ? uno : varios}`;

// ── Filtros de la bandeja, en la URL ──────────────────────────────────────────────────────────────────────────────────

export interface EstadoListaCartas {
  /** Solo SuperAdmin. */
  empresa: string | null;
  /** Radicado, número de comparendo o placa. */
  buscar: string;
  /** Uno o varios estados separados por coma. */
  estado: string;
  organismo: string;
  desde: string;
  hasta: string;
  vencidas: boolean;
  porConfirmar: boolean;
  pagina: number;
  tamano: number;
}

export const TAMANO_CARTAS = 20;
export const LISTA_POR_DEFECTO: EstadoListaCartas = {
  empresa: null, buscar: "", estado: "", organismo: "", desde: "", hasta: "", vencidas: false, porConfirmar: false, pagina: 1, tamano: TAMANO_CARTAS,
};

/** Las cartas que FLIT está armando o enviando: cambian solas. */
export const ESTADOS_EN_CURSO = "EnPreparacion,Enviando";
export const enCurso = (estado: string) => ESTADOS_EN_CURSO.split(",").includes(estado);

const FECHA = /^\d{4}-\d{2}-\d{2}$/;
const UUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;

/** Solo lo que difiere de fábrica: la bandeja recién abierta deja la URL limpia. */
export function listaAParams(e: EstadoListaCartas): URLSearchParams {
  const p = new URLSearchParams();
  if (e.empresa) p.set("empresa", e.empresa);
  if (e.buscar.trim()) p.set("buscar", e.buscar.trim());
  for (const clave of ["estado", "organismo", "desde", "hasta"] as const) if (e[clave]) p.set(clave, e[clave]);
  for (const clave of ["vencidas", "porConfirmar"] as const) if (e[clave]) p.set(clave, "true");
  if (e.pagina > 1) p.set("pagina", String(e.pagina));
  if (e.tamano !== TAMANO_CARTAS) p.set("tamano", String(e.tamano));
  return p;
}

/** La inversa. Lo que la API rechazaría (un estado o un identificador que no existen) se ignora: la lista nunca abre con error. */
export function listaDeParams(p: LectorParams): EstadoListaCartas {
  const siCumple = (clave: string, re: RegExp) => {
    const v = p.get(clave) ?? "";
    return re.test(v) ? v : "";
  };
  const entero = (clave: string, maximo: number, defecto: number) => {
    const n = Number(p.get(clave));
    return Number.isInteger(n) && n >= 1 && n <= maximo ? n : defecto;
  };
  return {
    empresa: siCumple("empresa", UUID) || null,
    buscar: (p.get("buscar") ?? "").trim(),
    estado: (p.get("estado") ?? "").split(",").filter((e) => Object.hasOwn(ESTADO_CARTA, e)).join(","),
    organismo: siCumple("organismo", UUID),
    desde: siCumple("desde", FECHA),
    hasta: siCumple("hasta", FECHA),
    vencidas: p.get("vencidas") === "true",
    porConfirmar: p.get("porConfirmar") === "true",
    pagina: entero("pagina", 100_000, 1),
    tamano: entero("tamano", 200, TAMANO_CARTAS),
  };
}

export function listaAFiltros(e: EstadoListaCartas): FiltrosCartas {
  return {
    empresa: e.empresa ?? undefined,
    buscar: e.buscar.trim() || undefined,
    estado: e.estado ? e.estado.split(",") : undefined,
    organismo: e.organismo || undefined,
    desde: e.desde || undefined,
    hasta: e.hasta || undefined,
    vencidas: e.vencidas || undefined,
    porConfirmar: e.porConfirmar || undefined,
  };
}

/** ¿Hay algo filtrando? La empresa no cuenta: es de quién se mira, no un filtro. */
export const hayFiltros = (e: EstadoListaCartas) => !!(e.buscar.trim() || e.estado || e.organismo || e.desde || e.hasta || e.vencidas || e.porConfirmar);

export type TarjetaCartas = "porRadicar" | "envioFallido" | "porConfirmar" | "vencidas" | "enCurso";

/** Lo que pide atención, con su cuenta: cada tarjeta es un filtro. */
export const TARJETAS_CARTAS: readonly { id: TarjetaCartas; texto: string; filtro: Partial<EstadoListaCartas> }[] = [
  { id: "porRadicar", texto: "Por radicar", filtro: { estado: "PorRadicar" } },
  { id: "envioFallido", texto: "Envío fallido", filtro: { estado: "EnvioFallido" } },
  { id: "porConfirmar", texto: "Respuesta por registrar", filtro: { porConfirmar: true } },
  { id: "vencidas", texto: "Plazo vencido", filtro: { vencidas: true } },
  { id: "enCurso", texto: "En curso", filtro: { estado: ESTADOS_EN_CURSO } },
];

const SIN_TARJETA = { estado: "", vencidas: false, porConfirmar: false };

export function tarjetaActiva(e: EstadoListaCartas): TarjetaCartas | null {
  const actual = { estado: e.estado, vencidas: e.vencidas, porConfirmar: e.porConfirmar };
  return TARJETAS_CARTAS.find((t) => JSON.stringify(actual) === JSON.stringify({ ...SIN_TARJETA, ...t.filtro }))?.id ?? null;
}

/** Elegir una tarjeta reemplaza a la anterior y conserva la búsqueda, el organismo y las fechas; volver a tocarla la suelta. */
export function elegirTarjeta(e: EstadoListaCartas, id: TarjetaCartas): EstadoListaCartas {
  const filtro = tarjetaActiva(e) === id ? {} : TARJETAS_CARTAS.find((t) => t.id === id)?.filtro;
  return { ...e, ...SIN_TARJETA, ...filtro, pagina: 1 };
}

export const cuentaDeTarjeta = (r: ResumenCartas | null, id: TarjetaCartas): number | null => r?.[id] ?? null;

/** Opciones del filtro «Estado»; las dos en curso van juntas, como en su tarjeta. */
export const OPCIONES_ESTADO_CARTA: readonly { valor: string; texto: string }[] = [
  { valor: ESTADOS_EN_CURSO, texto: "En curso" },
  ...["PorRadicar", "Enviada", "EnvioFallido", "Descartada"].map((valor) => ({ valor, texto: ESTADO_CARTA[valor].texto })),
];

/** El que trae la URL puede ser otro: se nombra con sus partes para que el filtro nunca diga «Todos» estando puesto. */
export function opcionesEstadoCarta(actual: string): readonly { valor: string; texto: string }[] {
  if (!actual || OPCIONES_ESTADO_CARTA.some((o) => o.valor === actual)) return OPCIONES_ESTADO_CARTA;
  return [...OPCIONES_ESTADO_CARTA, { valor: actual, texto: actual.split(",").map((e) => ESTADO_CARTA[e]?.texto ?? e).join(" o ") }];
}

// ── Qué decir de cada carta ───────────────────────────────────────────────────────────────────────────────────────────

export interface RespuestasCarta {
  /** Con respuesta que resuelve (la que no es de fondo no cuenta: el comparendo sigue esperando). */
  contestados: number;
  esperan: number;
  /** «2 favorables», «1 sin respuesta de fondo»… */
  detalle: string[];
}

type Cuentas = Pick<CartaFila, "total" | "respondidos" | "favorables" | "desfavorables" | "sinFondo">;

export function respuestasDe(c: Cuentas): RespuestasCarta {
  const contestados = c.respondidos - c.sinFondo;
  // Dejaron de aparecer con la carta enviada: ni a favor ni en contra hasta que alguien lo confirme.
  const porConfirmar = contestados - c.favorables - c.desfavorables;
  return {
    contestados,
    esperan: c.total - contestados,
    detalle: [
      c.favorables > 0 && contar(c.favorables, "favorable", "favorables"),
      c.desfavorables > 0 && contar(c.desfavorables, "desfavorable", "desfavorables"),
      porConfirmar > 0 && `${porConfirmar.toLocaleString("es-CO")} por confirmar`,
      c.sinFondo > 0 && `${c.sinFondo.toLocaleString("es-CO")} sin respuesta de fondo`,
    ].filter((x): x is string => !!x),
  };
}

export interface PlazoFila {
  etiqueta: Etiqueta | null;
  texto: string | null;
}

/**
 * El plazo para responder, en la bandeja. La fila trae la fecha de la carta y una insistencia la corre: después de insistir se
 * dice en qué va, sin una fecha que ya no es la que cuenta. null = todavía no corre ningún plazo.
 */
export function plazoDeFila(c: CartaFila): PlazoFila | null {
  if (c.estado !== "Enviada") return null;
  const fecha = c.insistencias === 0 && c.fechaLimiteRespuesta ? formatoFecha(c.fechaLimiteRespuesta) : null;
  if (c.plazoVencido) return { etiqueta: { texto: "Vencido", tono: "danger" }, texto: fecha };
  if (respuestasDe(c).esperan === 0) return { etiqueta: null, texto: "Nada pendiente" };
  if (c.insistencias > 0) return { etiqueta: { texto: "Con insistencia", tono: "info" }, texto: "Espera respuesta" };
  return fecha ? { etiqueta: null, texto: `Hasta el ${fecha}` } : null;
}

/** Espera respuesta de fondo: la misma regla de la API (`LecturaCartas.Pendientes`). */
export const esperaRespuesta = (r: Pick<RenglonCarta, "estado" | "sentido">) => r.estado === "Enviado" && (r.sentido === null || r.sentido === "SinFondo");

/** En qué va cada comparendo de la carta. */
export function situacionRenglon(r: Pick<RenglonCarta, "estado" | "sentido">): Etiqueta {
  if (r.sentido) return resultadoDp(r.sentido);
  return r.estado === "Enviado" ? { texto: "Espera respuesta", tono: "info" } : estadoDp(r.estado);
}

/** La fecha límite que hoy cuenta: la más próxima entre los que esperan, con la de la última insistencia que incluyó a cada uno. */
export function limiteVigente(d: CartaDetalle): string | null {
  const porComparendo = new Map<string, string>();
  for (const i of [...d.insistencias].sort((a, b) => a.numero - b.numero))
    if (i.estado === "Enviada" && i.fechaLimiteRespuesta) for (const id of i.comparendoIds) porComparendo.set(id, i.fechaLimiteRespuesta);
  const limites = d.comparendos.filter(esperaRespuesta).map((r) => porComparendo.get(r.comparendoId) ?? d.carta.fechaLimiteRespuesta);
  return limites.filter((f): f is string => !!f).sort()[0] ?? null;
}

export interface AvisoCarta {
  id: "preparando" | "fallida" | "porRadicar" | "porRegistrar" | "vencida" | "descartada";
  tono: "info" | "warning" | "error";
  titulo: string;
  texto: string;
}

/** Qué pasa con la carta y qué sigue, de lo más urgente a lo menos. Vacío = solo queda esperar. */
/**
 * El motivo lo dice cuando volver a enviar fallaría igual (un comparendo que ya no aplica, un texto retirado): la salida es
 * descartarla y armar otra, no reintentar.
 */
export const debeDescartarse = (d: CartaDetalle): boolean => d.carta.estado === "EnvioFallido" && /descarta esta carta/i.test(d.motivoFallo ?? "");

const conPunto = (texto: string) => (/[.!?…]$/.test(texto) ? texto : `${texto}.`);

export function avisosDeCarta(d: CartaDetalle): AvisoCarta[] {
  const { carta } = d;
  const porCorreo = carta.canal === "Correo";
  if (enCurso(carta.estado))
    return [{ id: "preparando", tono: "info", titulo: porCorreo ? "La carta va en camino" : "Estamos armando el PDF", texto: "Esta página se actualiza sola. Puedes seguir con otra cosa." }];
  if (carta.estado === "EnvioFallido")
    return [{ id: "fallida", tono: "error", titulo: porCorreo ? "La carta no salió" : "No se pudo armar el PDF", texto: conPunto(d.motivoFallo?.trim() || "No quedó registrado el motivo") }];
  if (carta.estado === "Descartada")
    return [{ id: "descartada", tono: "info", titulo: "Esta carta se descartó", texto: "Nunca llegó al organismo. Sus comparendos quedaron libres para otra carta." }];
  if (carta.estado === "PorRadicar")
    return [{ id: "porRadicar", tono: "warning", titulo: "Falta radicarla en el organismo", texto: d.instrucciones ?? "Este organismo no recibe derechos de petición por correo: descarga el PDF y radícalo." }];
  const avisos: AvisoCarta[] = [];
  if (carta.porConfirmar)
    avisos.push({ id: "porRegistrar", tono: "warning", titulo: "Llegó una respuesta y falta registrarla", texto: "El organismo contestó por correo. Revisa qué dijo de cada comparendo." });
  if (carta.plazoVencido) {
    const limite = limiteVigente(d);
    const n = respuestasDe(carta).esperan;
    avisos.push({
      id: "vencida",
      tono: "warning",
      titulo: limite ? `El plazo para responder venció el ${formatoFecha(limite)}` : "El plazo para responder venció",
      texto: `${n === 1 ? "Sigue 1 comparendo" : `Siguen ${textoComparendos(n)}`} sin respuesta de fondo.${carta.puedeInsistir ? "" : " Ya hay una insistencia en camino."}`,
    });
  }
  return avisos;
}

// ── Los comparendos de la carta ───────────────────────────────────────────────────────────────────────────────────────

/** «Espera» incluye los que respondieron sin resolver de fondo. */
export type FiltroRenglones = "" | "Espera" | "Favorable" | "Desfavorable" | "SinFondo" | "FavorablePorConfirmar";

const cumple = (r: RenglonCarta, f: FiltroRenglones) => f === "" || (f === "Espera" ? esperaRespuesta(r) : r.sentido === f);

const NOMBRE_FILTRO: readonly [FiltroRenglones, string][] = [
  ["", "Todos"], ["Espera", "Esperan respuesta"], ["Favorable", "Favorables"], ["Desfavorable", "Desfavorables"], ["SinFondo", "Sin respuesta de fondo"], ["FavorablePorConfirmar", "Por confirmar"],
];

/** Solo los filtros que separan algo: con todos los comparendos en lo mismo no hay nada que elegir. */
export function filtrosDeRenglones(renglones: RenglonCarta[]): { valor: FiltroRenglones; etiqueta: string }[] {
  const cuentas = NOMBRE_FILTRO.map(([valor, texto]) => ({ valor, texto, n: renglones.filter((r) => cumple(r, valor)).length }));
  const utiles = cuentas.filter((c) => c.valor === "" || (c.n > 0 && c.n < renglones.length));
  return utiles.length < 2 ? [] : utiles.map((c) => ({ valor: c.valor, etiqueta: `${c.texto} (${c.n.toLocaleString("es-CO")})` }));
}

export const leerFiltroRenglones = (v: string | null): FiltroRenglones => NOMBRE_FILTRO.find(([valor]) => valor === v)?.[0] ?? "";

export function filtrarRenglones(renglones: RenglonCarta[], filtro: FiltroRenglones, buscar: string): RenglonCarta[] {
  const texto = buscar.trim().toUpperCase();
  return renglones.filter((r) => cumple(r, filtro) && (!texto || r.numero.toUpperCase().includes(texto) || !!r.placa?.toUpperCase().includes(texto)));
}

/** El nombre corto con que FLIT presenta cada argumento. La ficha solo trae la letra. */
export const NOMBRE_ARGUMENTO: Record<string, string> = {
  A: "Prescripción",
  B: "Prescripción del cobro",
  C: "Caducidad",
  D: "Propietario no infractor",
  E: "Culpa no probada",
  F: "Notificación",
  G: "Autorización y señalización",
  H: "Calibración",
  I: "Sin ubicación autorizada",
  J: "Acreditar competencia",
};

/** Qué alega la carta y en cuántos de sus comparendos. */
export function argumentosDeRenglones(renglones: RenglonCarta[]): { letra: string; nombre: string; total: number }[] {
  const cuenta = new Map<string, number>();
  for (const letra of renglones.flatMap((r) => r.argumentos)) cuenta.set(letra, (cuenta.get(letra) ?? 0) + 1);
  return [...cuenta].sort(([a], [b]) => a.localeCompare(b)).map(([letra, total]) => ({ letra, nombre: NOMBRE_ARGUMENTO[letra] ?? letra, total }));
}
