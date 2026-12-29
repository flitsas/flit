// Lógica pura de la bandeja y la ficha de las cartas (DP 2.0, S4.2): filtros en la URL y qué decirle a la gestora de cada carta.
import type { CartaDetalle, CartaFila, FiltrosCartas, Insistencia, MotivoSinPlazo, RenglonCarta, ResumenCartas } from "@/lib/cartasDp";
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
  { id: "porConfirmar", texto: "Respuesta por revisar", filtro: { porConfirmar: true } },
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

/** La lista desde otra pantalla, con el filtro de una tarjeta puesto. */
export function hrefCartas(empresa: string | null, id?: TarjetaCartas): string {
  const e = { ...LISTA_POR_DEFECTO, empresa };
  const query = listaAParams(id ? elegirTarjeta(e, id) : e).toString();
  return query ? `/cartas?${query}` : "/cartas";
}

/** Qué falta en las cartas vencidas: insistir en ellas o terminar la insistencia que ya se empezó. */
export function pieDeVencidas(r: Pick<ResumenCartas, "vencidas" | "porInsistir"> | null): string {
  if (!r || r.vencidas === 0) return "Sin respuesta en el plazo";
  if (r.porInsistir >= r.vencidas) return "Insistir ante el organismo";
  return r.porInsistir === 0 ? "Con una insistencia sin terminar" : `Falta insistir en ${r.porInsistir.toLocaleString("es-CO")}`;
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

/** Por qué ya no se vigila el plazo de un comparendo: la nota de su renglón, y cómo se dice de uno y de varios. */
export const SIN_PLAZO: Record<MotivoSinPlazo, { nota: string; uno: string; varios: string }> = {
  DejoDeAparecer: { nota: "Dejó de aparecer antes de que el organismo recibiera la carta.", uno: "dejó de aparecer", varios: "dejaron de aparecer" },
  Inactivado: { nota: "Se inactivó a mano.", uno: "se inactivó a mano", varios: "se inactivaron a mano" },
  Pagado: { nota: "Ya se pagó.", uno: "ya se pagó", varios: "ya se pagaron" },
};

/**
 * Por qué no corre ningún plazo en una carta enviada, aunque falte alguno por contestar. El motivo solo lo dicen sus renglones, que la
 * lista no trae. null = sí corre.
 */
export function sinPlazo(c: Cuentas & Pick<CartaFila, "limiteVigente">, renglones: RenglonCarta[] = []): string | null {
  if (c.limiteVigente) return null;
  const { esperan } = respuestasDe(c);
  if (esperan === 0) return "Nada pendiente";
  const [faltan, forma] = esperan === 1 ? (["El que falta", "uno"] as const) : (["Los que faltan", "varios"] as const);
  const motivos = renglones.filter(esperaRespuesta).map((r) => r.sinPlazo);
  if (motivos.length === 0 || motivos.includes(null)) return `${faltan} ${esperan === 1 ? "no tiene" : "no tienen"} plazo que vigilar`;
  const frases = Object.entries(SIN_PLAZO).filter(([m]) => motivos.includes(m as MotivoSinPlazo)).map(([, x]) => x[forma]);
  return `${faltan} ${new Intl.ListFormat("es", { type: "disjunction" }).format(frases)}`;
}

/** El plazo para responder, en la bandeja: la fecha que cuenta hoy, con lo que haya movido una insistencia. null = no corre ninguno. */
export function plazoDeFila(c: CartaFila): PlazoFila | null {
  if (c.estado !== "Enviada") return null;
  const fecha = c.limiteVigente && formatoFecha(c.limiteVigente);
  if (c.plazoVencido) return { etiqueta: { texto: "Vencido", tono: "danger" }, texto: c.puedeInsistir ? fecha : [fecha, "insistencia sin terminar"].filter(Boolean).join(" · ") };
  if (respuestasDe(c).esperan === 0) return { etiqueta: null, texto: "Nada pendiente" };
  const texto = fecha ? `Hasta el ${fecha}` : sinPlazo(c);
  if (c.insistencias > 0) return { etiqueta: { texto: "Con insistencia", tono: "info" }, texto };
  return { etiqueta: null, texto };
}

/** Espera respuesta de fondo: la misma regla de la API (`LecturaCartas.Pendientes`). */
export const esperaRespuesta = (r: Pick<RenglonCarta, "estado" | "sentido">) => r.estado === "Enviado" && (r.sentido === null || r.sentido === "SinFondo");

/** Por los que se puede insistir cuando vence el plazo. */
export const conPlazo = (r: Pick<RenglonCarta, "estado" | "sentido" | "sinPlazo">) => esperaRespuesta(r) && !r.sinPlazo;

/** En qué va cada comparendo de la carta. */
export function situacionRenglon(r: Pick<RenglonCarta, "estado" | "sentido">): Etiqueta {
  if (r.sentido) return resultadoDp(r.sentido);
  return r.estado === "Enviado" ? { texto: "Espera respuesta", tono: "info" } : estadoDp(r.estado);
}

export interface AvisoCarta {
  id: "preparando" | "fallida" | "porRadicar" | "porRegistrar" | "porLeer" | "insistenciaEnCurso" | "insistenciaFallida" | "insistenciaPorRadicar" | "insistenciaContestada" | "vencida" | "descartada";
  tono: "info" | "warning" | "error";
  titulo: string;
  texto: string;
}

/** Volver a enviarla fallaría igual (un comparendo que ya no aplica, un texto retirado): la salida es descartarla y armar otra. */
export const debeDescartarse = (d: CartaDetalle): boolean => d.carta.estado === "EnvioFallido" && !d.reintentable;

/** La insistencia que todavía no llega al organismo. Hay una sola a la vez: mientras exista no se puede insistir de nuevo. */
export const insistenciaPendiente = (d: Pick<CartaDetalle, "insistencias">): Insistencia | null => d.insistencias.find((i) => i.estado !== "Enviada" && i.estado !== "Descartada") ?? null;

const deLaInsistencia = (d: CartaDetalle, i: Insistencia) => d.comparendos.filter((r) => i.comparendoIds.includes(r.comparendoId));

/** Con cuántos sale una insistencia si se vuelve a armar: la API deja fuera los demás. */
export const siguenEnInsistencia = (d: CartaDetalle, i: Insistencia): number => deLaInsistencia(d, i).filter(conPlazo).length;

/** Su PDF ya está armado y dejó de ser cierto (lo dice la API). La que falla por correo se arma otra vez al reintentar. */
function loQueCambio(d: CartaDetalle, i: Insistencia): Pick<AvisoCarta, "titulo" | "texto"> {
  const yaNo = deLaInsistencia(d, i).filter((r) => !esperaRespuesta(r));
  // Todos siguen esperando, pero el escrito dice otra cosa. La API no dice cuál de las tres pasó.
  if (yaNo.length === 0)
    return { titulo: "El escrito de la insistencia ya no es exacto", texto: "Después de armarlo, el organismo contestó sin resolver, avisó que está en estudio o amplió el plazo, o se anuló una respuesta registrada. No la radiques: revisa sus correos, descártala y arma otra si hace falta." };
  const [uno, todos] = [yaNo.length === 1, yaNo.length === i.comparendoIds.length];
  const cuantos = `${yaNo.length.toLocaleString("es-CO")} de los ${textoComparendos(i.comparendoIds.length)} de la insistencia`;
  // Que un comparendo deje de aparecer no es una respuesta del organismo.
  if (yaNo.some((r) => r.respuestaAutomatica))
    return {
      titulo: !todos ? `${cuantos} ya no ${uno ? "espera" : "esperan"} respuesta` : uno ? "El comparendo de la insistencia ya no espera respuesta" : "Los comparendos de la insistencia ya no esperan respuesta",
      texto: todos ? "No la radiques: descártala." : `No la radiques: descártala y arma otra sin ${uno ? "ese comparendo" : "esos comparendos"}.`,
    };
  return {
    titulo: !todos ? `El organismo ya respondió por ${cuantos}` : uno ? "El organismo ya respondió" : "El organismo ya respondió por todos los comparendos de la insistencia",
    texto: todos ? "No la radiques: descártala." : `No la radiques: descártala y arma otra, para no reclamar por ${uno ? "el que ya tiene respuesta" : "los que ya tienen respuesta"}.`,
  };
}

/** No queda por quién insistir. Si queda alguno, en una que falló manda el motivo: volvería a fallar. */
const yaNoHaceFalta = (d: CartaDetalle, i: Insistencia): boolean => !i.reintentable && !deLaInsistencia(d, i).some(conPlazo);

function avisoDeInsistencia(d: CartaDetalle): AvisoCarta[] {
  const i = insistenciaPendiente(d);
  if (!i) return [];
  const porCorreo = i.canal === "Correo";
  if (enCurso(i.estado))
    return [{ id: "insistenciaEnCurso", tono: "info", titulo: porCorreo ? "La insistencia va en camino" : "Estamos armando el PDF de la insistencia", texto: "Esta página se actualiza sola. Puedes seguir con otra cosa." }];
  if (i.estado === "EnvioFallido" && yaNoHaceFalta(d, i))
    return [{ id: "insistenciaFallida", tono: "warning", titulo: "Esta insistencia ya no hace falta", texto: "Ya no hay que insistir por ninguno de sus comparendos. Solo falta descartarla." }];
  if (i.estado === "EnvioFallido")
    return [{ id: "insistenciaFallida", tono: "error", titulo: porCorreo ? "La insistencia no salió" : "No se pudo armar el PDF de la insistencia", texto: comoFrase(i.motivoFallo?.trim() || "No quedó registrado el motivo") }];
  // Si contestaron por todos, eso es lo que se dice. «Contestada» deja registrarla: pudo radicarse antes de que se pagaran.
  if (yaNoHaceFalta(d, i) && deLaInsistencia(d, i).some(esperaRespuesta))
    return [{ id: "insistenciaContestada", tono: "warning", titulo: "Esta insistencia ya no hace falta", texto: "Ya no hay que insistir por ninguno de sus comparendos. No la radiques: descártala." }];
  if (!i.sigueCierta) return [{ id: "insistenciaContestada", tono: "warning", ...loQueCambio(d, i) }];
  return [{ id: "insistenciaPorRadicar", tono: "warning", titulo: "Falta radicar la insistencia en el organismo", texto: d.instrucciones ?? "Este organismo no recibe derechos de petición por correo: descarga el PDF y radícalo." }];
}

/**
 * Se ofrece insistir: venció el plazo, no hay otra insistencia a medias y no llegó una respuesta sin registrar. El escrito afirma
 * que no contestaron, así que primero se registra lo que haya llegado.
 */
export const seInsiste = (c: Pick<CartaFila, "estado" | "puedeInsistir" | "porConfirmar">): boolean => c.estado === "Enviada" && c.puedeInsistir && !c.porConfirmar;

/** El motivo de un fallo como frase entera: la API lo escribe para ir también a mitad de otra. */
export const comoFrase = (texto: string) => `${texto.charAt(0).toUpperCase()}${texto.slice(1)}${/[.!?…]$/.test(texto) ? "" : "."}`;

/** Qué pasa con la carta y qué sigue, de lo más urgente a lo menos. Vacío = solo queda esperar. */
export function avisosDeCarta(d: CartaDetalle): AvisoCarta[] {
  const { carta } = d;
  const porCorreo = carta.canal === "Correo";
  if (enCurso(carta.estado))
    return [{ id: "preparando", tono: "info", titulo: porCorreo ? "La carta va en camino" : "Estamos armando el PDF", texto: "Esta página se actualiza sola. Puedes seguir con otra cosa." }];
  if (carta.estado === "EnvioFallido")
    return [{ id: "fallida", tono: "error", titulo: porCorreo ? "La carta no salió" : "No se pudo armar el PDF", texto: comoFrase(d.motivoFallo?.trim() || "No quedó registrado el motivo") }];
  if (carta.estado === "Descartada")
    return [{ id: "descartada", tono: "info", titulo: "Esta carta se descartó", texto: "Nunca llegó al organismo. Sus comparendos quedaron libres para otra carta." }];
  if (carta.estado === "PorRadicar")
    return [{ id: "porRadicar", tono: "warning", titulo: "Falta radicarla en el organismo", texto: d.instrucciones ?? "Este organismo no recibe derechos de petición por correo: descarga el PDF y radícalo." }];
  const avisos: AvisoCarta[] = [];
  if (carta.porConfirmar)
    avisos.push({ id: "porRegistrar", tono: "warning", titulo: "Llegó una respuesta y falta registrarla", texto: "El organismo contestó por correo. Revisa qué dijo de cada comparendo." });
  else if (carta.correoPorLeer)
    avisos.push({ id: "porLeer", tono: "warning", titulo: "Llegó un correo del organismo y falta leerlo", texto: "FLIT no reconoció si contesta la petición. Está más abajo, en «Respuesta del organismo por correo»: léelo y, si contesta, registra la respuesta. El aviso se quita al registrarla o al insistir." });
  const deInsistencia = avisoDeInsistencia(d);
  avisos.push(...deInsistencia);
  // Con una insistencia a medias lo que sigue es terminarla: el plazo vencido ya está en su tarjeta.
  if (carta.plazoVencido && deInsistencia.length === 0) {
    const limite = carta.limiteVigente;
    const n = d.comparendos.filter(conPlazo).length;
    avisos.push({
      id: "vencida",
      tono: "warning",
      titulo: limite ? `El plazo para responder venció el ${formatoFecha(limite)}` : "El plazo para responder venció",
      texto: `${n === 1 ? "Sigue 1 comparendo" : `Siguen ${textoComparendos(n)}`} sin respuesta de fondo.${carta.puedeInsistir && carta.porConfirmar ? " Registra primero la respuesta que llegó; después podrás insistir por los que falten." : ""}`,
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

/** Qué alega la carta, con los nombres del texto con que salió, y en cuántos de sus comparendos. */
export const contarArgumentos = (argumentos: CartaDetalle["argumentos"], renglones: RenglonCarta[]): { letra: string; nombre: string; total: number }[] =>
  argumentos.map((a) => ({ ...a, total: renglones.filter((r) => r.argumentos.includes(a.letra)).length }));
