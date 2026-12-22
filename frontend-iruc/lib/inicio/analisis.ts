/**
 * Cálculos del Inicio de IRUC (Fase 1): todo sale de datos que el servidor ya entrega. Funciones puras, sin red,
 * para poder probarlas con casos concretos.
 */
import type { RegistroHistorial } from "../consulta/tipos";
import type { CupoServicio } from "../habilitaciones/mi-cupo";
import type { FilaMes, HabilitacionInicio } from "./api";
import { moverDia } from "./api";
import { MIN_CONSULTAS_PROVEEDOR, UMBRAL_ATENCION, fallosAltos, type ProveedorFallos } from "./fallos";

/** Con este porcentaje de cupo restante (o menos) se avisa. */
export const UMBRAL_CUPO_BAJO = 0.2;
/** Con este porcentaje de cupo restante (o menos) el aviso es de peligro. */
export const UMBRAL_CUPO_CRITICO = 0.05;
/** Días para vencer en los que se avisa; con 7 o menos es de peligro. */
export const DIAS_AVISO_VENCIMIENTO = [30, 15, 7] as const;
export const MAX_RENGLONES = 3;
/** Días sin consultar para marcar a una compañía. */
export const DIAS_SIN_CONSULTAR = 14;

export type Severidad = "peligro" | "atencion";

/** A qué pestaña lleva el botón de un renglón. */
export type DestinoAccion = "cupo" | "fallos" | "proveedores" | "compania";

export interface Pendiente {
  id: string;
  tipo: "cupo" | "vence" | "fallos" | "proveedor" | "saldo";
  severidad: Severidad;
  titulo: string;
  detalle: string;
  /** Avance para la mini barra (0 a 100) y su texto. */
  barra: { pct: number; texto: string };
  /** Qué hace el botón; null = sin botón (quien no tiene a dónde ir). */
  accion: { destino: DestinoAccion; texto: string; /** Para «Ver compañía». */ companiaId?: string } | null;
  /** Para ordenar dentro de una severidad: menor = más urgente. */
  urgencia: number;
}

const plural = (n: number, uno: string, varios: string) => `${n} ${n === 1 ? uno : varios}`;
const num = (n: number) => new Intl.NumberFormat("es-CO").format(n);

/** Días que alcanza el cupo al ritmo del mes: consultas que quedan ÷ consultas cobradas por día. Null si no hay ritmo. */
export function diasQueAlcanza(quedan: number, exitosasDelMes: number, diaDelMes: number): number | null {
  if (quedan <= 0 || exitosasDelMes <= 0 || diaDelMes <= 0) return null;
  const porDia = exitosasDelMes / diaDelMes;
  return Math.max(1, Math.round(quedan / porDia));
}

/**
 * Días que alcanza el cupo de toda la compañía, con el mismo dato que «Cupo por servicio» (`alcanzaDias` del servidor):
 * el menor de los servicios que todavía tienen cupo, o sea hasta cuándo puedes consultar sin que se agote alguno.
 * Null si el servidor no lo informa para ninguno.
 */
export function diasQueAlcanzaServicios(servicios: CupoServicio[]): number | null {
  const dias = servicios.filter((s) => (s.cuposDisponibles ?? 0) > 0 && s.alcanzaDias != null).map((s) => s.alcanzaDias as number);
  return dias.length > 0 ? Math.min(...dias) : null;
}

/** Más allá de un año no se da la cifra: «2793 días» no le sirve a nadie. */
export const MAX_DIAS_CON_CIFRA = 365;

/** «te alcanza unos 63 días» o, si pasa de un año, «te alcanza más de un año». */
export function textoAlcanza(dias: number): string {
  if (dias > MAX_DIAS_CON_CIFRA) return "te alcanza más de un año";
  return `te alcanza unos ${dias} ${dias === 1 ? "día" : "días"}`;
}

/** Día del mes (1 a 31) de un día YYYY-MM-DD. */
export const diaDelMes = (hoy: string): number => Number(hoy.slice(8, 10));

/** Variación porcentual entera; null si no hay base con qué comparar. */
export function variacionPct(actual: number, anterior: number): number | null {
  if (!Number.isFinite(anterior) || anterior <= 0) return null;
  return Math.round(((actual - anterior) / anterior) * 100);
}

/** «9 % más consultas que el mes pasado», «3 % menos que…», «Igual que…»; null si no se puede comparar. */
export function textoVariacion(actual: number, anterior: number | null | undefined, sustantivo = ""): string | null {
  if (anterior == null) return null;
  const v = variacionPct(actual, anterior);
  if (v === null) return null;
  const cosa = sustantivo ? ` ${sustantivo}` : "";
  if (v === 0) return `Igual${cosa} que el mes pasado`;
  return `${Math.abs(v)} % ${v > 0 ? "más" : "menos"}${cosa} que el mes pasado`;
}

const MESES = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
/**
 * «18 de enero» de un día YYYY-MM-DD. Con `hoy`, agrega el año si la fecha cae en otro año calendario o a más de unos
 * 6 meses («1 de noviembre de 2027»): sin año parecería una fecha pasada.
 */
export function fechaCorta(dia: string, hoy?: string): string {
  const base = `${Number(dia.slice(8, 10))} de ${MESES[Number(dia.slice(5, 7)) - 1]}`;
  if (!hoy) return base;
  const lejos = diasHasta(hoy, dia) > 183;
  return dia.slice(0, 4) !== hoy.slice(0, 4) || lejos ? `${base} de ${dia.slice(0, 4)}` : base;
}

export const tasaExito = (t: { consultas: number; exitosas: number }): number | null => (t.consultas > 0 ? (t.exitosas / t.consultas) * 100 : null);
/** Lo que se paga en promedio por consulta cobrada (exitosa). */
export const costoPorConsulta = (t: { exitosas: number; ingreso: number }): number | null => (t.exitosas > 0 ? t.ingreso / t.exitosas : null);

/** Días que faltan para un día YYYY-MM-DD, contados desde `hoy`. */
export function diasHasta(hoy: string, dia: string): number {
  return Math.round((Date.parse(`${dia}T00:00:00Z`) - Date.parse(`${hoy}T00:00:00Z`)) / 86_400_000);
}

const fechaLegible = (dia: string) => `${dia.slice(8, 10)}/${dia.slice(5, 7)}/${dia.slice(0, 4)}`;

export interface EntradaPendientes {
  hoy: string;
  habilitaciones: HabilitacionInicio[];
  /** Cupo por servicio de «Mi cupo» (solo el administrador de la compañía); da el vencimiento. */
  cupoServicios?: CupoServicio[] | null;
  /** Solo el Super Admin sin compañía elegida: un renglón por compañía en vez de uno global. */
  porCompania?: boolean;
  /** Etiqueta de la compañía (nombre oficial) para su renglón. */
  nombreCompania?: (companiaId: string | undefined, guardado: string | undefined) => string | undefined;
  /** ¿La persona tiene a dónde ir para recargar o ver su cupo? */
  puedeVerCupo: boolean;
  /** Fallos de hoy y lo normal (promedio diario de 30 días, null si no hay base). Sin dato, no hay renglón. */
  fallosHoy?: { hoy: number; normal: number | null } | null;
  /** Proveedores de los últimos 30 días (solo Super Admin). */
  proveedores?: ProveedorFallos[] | null;
  /** Habilitaciones por vencer por compañía (solo Super Admin, de GET /habilitaciones). */
  vencenCompania?: { id: string; compania: string; servicio: string; dias: number; fin: string }[] | null;
  /** Compañías a las que les alcanza el saldo 14 días o menos (solo Super Admin). */
  alcanzanCompania?: { tenantId: string; compania: string; dias: number }[] | null;
  /** Super Admin: el botón de fallos lleva a «Proveedores». */
  superAdmin?: boolean;
}

function renglonCupo(id: string, nombre: string | null, total: number, usado: number, puedeVerCupo: boolean): Pendiente | null {
  if (total <= 0) return null;
  const quedan = Math.max(0, total - usado);
  const restante = quedan / total;
  if (quedan > Math.ceil(total * UMBRAL_CUPO_BAJO)) return null;
  const usadoPct = Math.min(100, Math.round(((total - quedan) / total) * 100));
  const agotado = quedan === 0;
  const cabeza = nombre ? `${nombre}: ` : "";
  return {
    id,
    tipo: "cupo",
    severidad: agotado || restante <= UMBRAL_CUPO_CRITICO ? "peligro" : "atencion",
    titulo: agotado
      ? `${cabeza}Se agotó el cupo del ciclo`
      : `${cabeza}${nombre ? "Quedan" : "Te quedan"} ${plural(quedan, "consulta", "consultas")} del ciclo`,
    detalle: nombre
      ? `Usó el ${usadoPct} % de las ${num(total)} de este ciclo. Cuando se agoten, sus consultas se rechazan.`
      : `Usaste el ${usadoPct} % de las ${num(total)} de este ciclo. Cuando se agoten, las consultas se rechazan hasta la siguiente recarga.`,
    barra: { pct: usadoPct, texto: `${num(total - quedan)} de ${num(total)}` },
    accion: puedeVerCupo ? { destino: "cupo", texto: nombre ? "Ver cupos" : "Ver mi cupo" } : null,
    urgencia: restante,
  };
}

/** Días que faltan para vencer un servicio: el que da el servidor o, si falta, el que sale de la fecha de fin. */
export function diasParaVencer(s: CupoServicio, hoy: string): number | null {
  if (s.diasParaVencer != null) return s.diasParaVencer;
  if (s.periodoFin) return diasHasta(hoy, s.periodoFin.slice(0, 10));
  return null;
}

/**
 * Renglones de «Para atender»: cupo bajo (20 % o menos) y servicios que vencen en 30, 15 o 7 días. Primero los de
 * peligro y dentro de cada grupo el más urgente. Devuelve todos; la pantalla muestra los 3 primeros.
 */
export function construirPendientes(e: EntradaPendientes): Pendiente[] {
  const lista: Pendiente[] = [];
  if (e.porCompania) {
    const grupos = new Map<string, { nombre: string; total: number; usado: number }>();
    for (const h of e.habilitaciones) {
      const clave = h.companiaId ?? h.cliente ?? "";
      const g = grupos.get(clave) ?? {
        nombre: e.nombreCompania?.(h.companiaId, h.cliente) ?? h.cliente ?? "Compañía",
        total: 0,
        usado: 0,
      };
      g.total += h.total;
      g.usado += h.usado;
      grupos.set(clave, g);
    }
    for (const [clave, g] of grupos) {
      const r = renglonCupo(`cupo-${clave}`, g.nombre, g.total, g.usado, e.puedeVerCupo);
      if (r) lista.push(r);
    }
  } else {
    const total = e.habilitaciones.reduce((s, h) => s + h.total, 0);
    const usado = e.habilitaciones.reduce((s, h) => s + h.usado, 0);
    const r = renglonCupo("cupo", null, total, usado, e.puedeVerCupo);
    if (r) lista.push(r);
  }

  // Servicios agotados: peligro, antes que cualquier ámbar. Quien ve dinero los toma de «Mi cupo»; el usuario común, de /servicios.
  if (e.porCompania) {
    const por = new Map<string, { id: string; nombre: string }>();
    e.habilitaciones.forEach((h, i) => {
      if (h.total <= 0 || h.usado < h.total) return;
      const compania = e.nombreCompania?.(h.companiaId, h.cliente) ?? h.cliente ?? "Compañía";
      por.set(`${h.companiaId ?? h.cliente ?? ""}-${h.id}-${i}`, { id: `${h.companiaId ?? h.cliente ?? ""}-${h.id}-${i}`, nombre: `${compania}: ${h.nombre}` });
    });
    for (const a of por.values()) {
      lista.push({
        id: `agotado-${a.id}`,
        tipo: "cupo",
        severidad: "peligro",
        titulo: `${a.nombre} está agotado`,
        detalle: "Sus consultas se rechazan hasta que se recargue.",
        barra: { pct: 0, texto: "0 consultas disponibles" },
        accion: e.puedeVerCupo ? { destino: "cupo", texto: "Ver cupos" } : null,
        urgencia: -1,
      });
    }
  } else {
    const agotados: { id: string; nombre: string }[] = e.cupoServicios
      ? e.cupoServicios.filter((s) => s.estado === "Agotado" || s.cuposDisponibles === 0).map((s) => ({ id: s.habilitacionId, nombre: s.servicioNombre }))
      : e.habilitaciones.filter((h) => h.total > 0 && h.usado >= h.total).map((h, i) => ({ id: `${h.id}-${i}`, nombre: h.nombre }));
    for (const a of agotados) {
      lista.push({
        id: `agotado-${a.id}`,
        tipo: "cupo",
        severidad: "peligro",
        titulo: `Tu servicio ${a.nombre} está agotado`,
        detalle: "Las consultas se rechazan hasta que lo recargues.",
        barra: { pct: 0, texto: "0 consultas disponibles" },
        accion: e.puedeVerCupo ? { destino: "cupo", texto: "Recargar" } : null,
        urgencia: -1,
      });
    }
  }

  const tope = DIAS_AVISO_VENCIMIENTO[0];
  for (const s of e.cupoServicios ?? []) {
    const dias = diasParaVencer(s, e.hoy);
    if (dias === null || dias > tope) continue;
    const fin = s.periodoFin ? fechaLegible(s.periodoFin.slice(0, 10)) : null;
    const vencido = dias < 0;
    lista.push({
      id: `vence-${s.habilitacionId}`,
      tipo: "vence",
      severidad: dias <= DIAS_AVISO_VENCIMIENTO[2] ? "peligro" : "atencion",
      titulo: vencido
        ? `Tu servicio ${s.servicioNombre} venció`
        : dias === 0
          ? `Tu servicio ${s.servicioNombre} vence hoy`
          : `Tu servicio ${s.servicioNombre} vence en ${plural(dias, "día", "días")}`,
      detalle: `${fin ? `${vencido ? "Venció" : "Vence"} el ${fin}. ` : ""}${vencido ? "Ya no puedes consultarlo." : "Después no podrás consultarlo."}`,
      barra: {
        pct: vencido ? 0 : Math.round((Math.min(dias, tope) / tope) * 100),
        texto: vencido ? "Vencido" : `Faltan ${dias} de ${tope} días`,
      },
      accion: e.puedeVerCupo ? { destino: "cupo", texto: "Ver mi cupo" } : null,
      urgencia: dias,
    });
  }

  if (e.fallosHoy && fallosAltos(e.fallosHoy.hoy, e.fallosHoy.normal)) {
    const { hoy: n, normal } = e.fallosHoy;
    lista.push({
      id: "fallos-hoy",
      tipo: "fallos",
      severidad: "peligro",
      titulo: `Hoy fallaron ${n} ${n === 1 ? "consulta" : "consultas"}`,
      detalle: normal !== null ? `Lo normal son ${normal}. Quedan registradas; no se cobran.` : "Quedan registradas; no se cobran.",
      barra: {
        pct: normal === null || normal === 0 ? 100 : Math.min(100, Math.round((normal / n) * 100)),
        texto: normal === null ? `${n} hoy` : `${n} hoy · normal ${normal}`,
      },
      accion: { destino: e.superAdmin ? "proveedores" : "fallos", texto: e.superAdmin ? "Ver proveedores" : "Ver fallos" },
      urgencia: -3,
    });
  }
  for (const p of e.proveedores ?? []) {
    if (p.consultas < MIN_CONSULTAS_PROVEEDOR || p.tasaExito >= UMBRAL_ATENCION) continue;
    lista.push({
      id: `proveedor-${p.proveedor}`,
      tipo: "proveedor",
      severidad: "peligro",
      titulo: `${p.proveedor} responde mal`,
      detalle: `Solo el ${String(Math.round(p.tasaExito * 10) / 10).replace(".", ",")} % de sus consultas sale bien en los últimos 30 días.`,
      barra: { pct: Math.max(0, Math.min(100, Math.round(p.tasaExito))), texto: `${String(Math.round(p.tasaExito * 10) / 10).replace(".", ",")} % de éxito` },
      accion: { destino: "proveedores", texto: "Ver proveedores" },
      urgencia: -2 + p.tasaExito / 1000,
    });
  }
  for (const a of e.alcanzanCompania ?? []) {
    const ventana = 14;
    const fecha = new Date(`${e.hoy}T12:00:00Z`);
    fecha.setUTCDate(fecha.getUTCDate() + a.dias);
    const dd = `${String(fecha.getUTCDate()).padStart(2, "0")}/${String(fecha.getUTCMonth() + 1).padStart(2, "0")}`;
    lista.push({
      id: `saldo-compania-${a.tenantId}`,
      tipo: "saldo",
      severidad: a.dias <= 7 ? "peligro" : "atencion",
      titulo: `${a.compania}: saldo para ${plural(a.dias, "día", "días")}`,
      detalle: `Al ritmo de las últimas semanas se queda sin cupo el ${dd}.`,
      barra: { pct: Math.round((Math.min(a.dias, ventana) / ventana) * 100), texto: `Alcanza ${plural(a.dias, "día", "días")}` },
      accion: { destino: "compania", texto: "Ver compañía", companiaId: a.tenantId },
      urgencia: a.dias,
    });
  }
  for (const v of e.vencenCompania ?? []) {
    if (v.dias > tope) continue;
    lista.push({
      id: `vence-compania-${v.id}`,
      tipo: "vence",
      severidad: v.dias <= DIAS_AVISO_VENCIMIENTO[2] ? "peligro" : "atencion",
      titulo: v.dias === 0 ? `${v.compania}: ${v.servicio} vence hoy` : `${v.compania}: ${v.servicio} vence en ${plural(v.dias, "día", "días")}`,
      detalle: `Vence el ${fechaLegible(v.fin.slice(0, 10))}. Después no podrá consultarlo.`,
      barra: { pct: Math.round((Math.min(v.dias, tope) / tope) * 100), texto: `Faltan ${v.dias} de ${tope} días` },
      accion: e.puedeVerCupo ? { destino: "cupo", texto: "Ver cupos" } : null,
      urgencia: v.dias,
    });
  }

  const peso = (p: Pendiente) => (p.severidad === "peligro" ? 0 : 1);
  return lista.sort((a, b) => peso(a) - peso(b) || a.urgencia - b.urgencia);
}

/** Consultas de cada uno de los últimos `n` días (el más viejo primero), exitosas y fallidas. Rellena con ceros. */
export function consultasPorDia(
  historial: RegistroHistorial[],
  hoy: string,
  dia: (iso: string) => string,
  n = 30,
): { dia: string; exitosas: number; fallidas: number }[] {
  const mapa = new Map<string, { dia: string; exitosas: number; fallidas: number }>();
  for (let i = n - 1; i >= 0; i--) {
    const d = moverDia(hoy, -i);
    mapa.set(d, { dia: d, exitosas: 0, fallidas: 0 });
  }
  for (const r of historial) {
    const fila = mapa.get(dia(r.fecha));
    if (!fila) continue;
    if (r.resultado === "Exitosa") fila.exitosas++;
    else fila.fallidas++;
  }
  return [...mapa.values()];
}

const VENTANA_REPETIDA_MS = 24 * 60 * 60 * 1000;

/**
 * «Placas repetidas»: consultas cobradas de la misma placa y el mismo servicio dentro de 24 horas de otra cobrada
 * anterior. Devuelve SOLO cuántas son y cuánto se pagó por ellas: nunca las placas.
 */
export function placasRepetidas(historial: RegistroHistorial[]): {
  cantidad: number;
  pagado: number;
} {
  const cobradas = historial
    .filter((r) => r.resultado === "Exitosa" && r.placa && r.placa.trim() !== "")
    .map((r) => ({
      clave: `${r.servicioId}|${r.placa!.trim().toUpperCase()}`,
      t: Date.parse(r.fecha),
      precio: r.precioCobrado ?? 0,
    }))
    .sort((a, b) => a.t - b.t);
  const ultima = new Map<string, number>();
  let cantidad = 0;
  let pagado = 0;
  for (const c of cobradas) {
    const previa = ultima.get(c.clave);
    if (previa !== undefined && c.t - previa <= VENTANA_REPETIDA_MS) {
      cantidad++;
      pagado += c.precio;
    }
    ultima.set(c.clave, c.t);
  }
  return { cantidad, pagado };
}

export interface FilaPorServicio {
  id: string;
  nombre: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  ingreso: number;
  costo: number | null;
  margen: number | null;
}

/** Suma de dos valores que pueden ser null (null solo si ambos lo son). */
const sumaNula = (a: number | null, b: number | null) => (a === null && b === null ? null : (a ?? 0) + (b ?? 0));

/** Reporte del mes agrupado por servicio; el nombre sale de las habilitaciones (el reporte solo trae el código). */
export function agruparPorServicio(filas: FilaMes[], nombres: Map<string, string>): FilaPorServicio[] {
  const m = new Map<string, FilaPorServicio>();
  for (const f of filas) {
    const g = m.get(f.servicio) ?? {
      id: f.servicio,
      nombre: nombres.get(f.servicio) ?? f.servicio,
      consultas: 0,
      exitosas: 0,
      fallidas: 0,
      ingreso: 0,
      costo: null,
      margen: null,
    };
    g.consultas += f.consultas;
    g.exitosas += f.exitosas;
    g.fallidas += f.fallidas;
    g.ingreso += f.ingreso;
    g.costo = sumaNula(g.costo, f.costo);
    g.margen = sumaNula(g.margen, f.margen);
    m.set(f.servicio, g);
  }
  return [...m.values()].sort((a, b) => b.ingreso - a.ingreso);
}

export interface FilaPorCompania {
  id: string;
  nombre: string;
  consultas: number;
  exitosas: number;
  fallidas: number;
  ingreso: number;
  costo: number | null;
  margen: number | null;
}

export function agruparPorCompania(filas: FilaMes[]): FilaPorCompania[] {
  const m = new Map<string, FilaPorCompania>();
  for (const f of filas) {
    const g = m.get(f.tenantId) ?? {
      id: f.tenantId,
      nombre: f.cliente,
      consultas: 0,
      exitosas: 0,
      fallidas: 0,
      ingreso: 0,
      costo: null,
      margen: null,
    };
    g.consultas += f.consultas;
    g.exitosas += f.exitosas;
    g.fallidas += f.fallidas;
    g.ingreso += f.ingreso;
    g.costo = sumaNula(g.costo, f.costo);
    g.margen = sumaNula(g.margen, f.margen);
    m.set(f.tenantId, g);
  }
  return [...m.values()].sort((a, b) => b.ingreso - a.ingreso);
}

/** Último día (YYYY-MM-DD) con consulta de cada compañía dentro del historial cargado. */
export function ultimaConsultaPorCompania(historial: RegistroHistorial[], dia: (iso: string) => string): Map<string, string> {
  const m = new Map<string, string>();
  for (const r of historial) {
    if (!r.companiaId) continue;
    const d = dia(r.fecha);
    const prev = m.get(r.companiaId);
    if (!prev || d > prev) m.set(r.companiaId, d);
  }
  return m;
}

/** «Hoy», «Ayer» o «Hace N días» para una última consulta; null si no se sabe. */
export function textoHace(hoy: string, dia: string | undefined): string | null {
  if (!dia) return null;
  const n = diasHasta(dia, hoy);
  return n <= 0 ? "Hoy" : n === 1 ? "Ayer" : `Hace ${n} días`;
}

/**
 * Compañías que no consultaron en los últimos 14 días. `conocidas` son todas las que se sabe que existen y `activas`
 * las que consultaron en esos 14 días. Si no se conocen las activas, no se afirma nada (null).
 */
export function companiasSinConsultar(conocidas: string[], activas: string[] | null | undefined): string[] | null {
  if (!activas) return null;
  const set = new Set(activas);
  return conocidas.filter((id) => !set.has(id));
}
