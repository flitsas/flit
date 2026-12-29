// Tipos y utilidades puras del dashboard ejecutivo y la productividad (HU #13500 sobre la API de la HU #13498, §6.12 y §6.16).

export interface Kpis {
  deudaActivaTotal: number;
  comparendosConDeuda: number;
  dpFavorables: number;
  dpDesfavorables: number;
  /** 0 a 1; null cuando no hubo respuestas en el periodo. */
  tasaExitoDp: number | null;
  dpSinRespuesta: number;
  /** Solo los DP favorables confirmados (Frente 2). */
  ahorroAcumulado: number;
  /** Frente 2: favorables automáticos sin confirmar; no cuentan en la tasa ni en el ahorro de arriba. */
  ahorroPorConfirmar?: number;
  dpPorConfirmar?: number;
  radarCantidad: number;
  radarValor: number;
  radarHasta: string;
}

export interface PuntoMensual {
  periodo: string;
  ingresados: number;
  valorIngresado: number;
  dpEnviados: number;
  dpFavorables: number;
  ahorro: number;
  /** Frente 2: favorables automáticos sin confirmar del mes (no entran en `ahorro`). */
  dpPorConfirmar?: number;
  ahorroPorConfirmar?: number;
  pagosCc: number;
  pagosPc: number;
  pagosBc: number;
}

export interface TotalNit {
  nitId: string | null;
  nit: string | null;
  titular: string | null;
  total: number;
  activos: number;
  deudaActiva: number;
  conDp: number;
  pagados: number;
}

export interface Dashboard {
  alcance: { empresa: string | null; nit: string | null; desde: string; hasta: string };
  kpis: Kpis;
  mensual: PuntoMensual[];
  anual: { actual: (PuntoMensual | null)[]; anterior: (PuntoMensual | null)[] };
  porNit: TotalNit[];
}

export interface ComparendoRadar {
  id: string;
  tenantId: string;
  numero: string;
  placa: string | null;
  valorTotal: number | null;
  fechaLimiteGestion: string;
  secretariaTexto: string | null;
}

export interface FilaProductividad {
  usuarioId: string;
  usuario: string;
  gestionados: number;
  dpEnviados: number;
  contraventoresAsignados: number;
  pagos: number;
  avisosManuales: number;
  ocrRegistrados: number;
  respuestasOt: number;
  /** En cuántas cartas salieron sus DP: no es una métrica más, solo acompaña a `dpEnviados`. */
  cartasEnviadas?: number;
}

/** «en 3 cartas». Solo si son menos que los enviados: cuando cada comparendo salió en la suya, no dice nada nuevo. */
export const textoEnCartas = (enviados: number, cartas: number | null | undefined): string | null =>
  cartas && cartas < enviados ? `en ${cartas.toLocaleString("es-CO")} ${cartas === 1 ? "carta" : "cartas"}` : null;

export interface ComparendoMetrica {
  id: string;
  tenantId: string;
  numero: string;
  placa: string | null;
  valorTotal: number | null;
  fechaImposicion: string | null;
  pagado: boolean;
  tieneDp: boolean;
  /** Lo que hizo el usuario con el comparendo en el periodo (claves de métrica, sin «gestionados»). */
  acciones: string[];
}

const ACCION: Record<string, string> = {
  dpEnviados: "Envió DP",
  contraventoresAsignados: "Asignó contraventor",
  pagos: "Registró pago",
  avisosManuales: "Envió aviso",
  ocrRegistrados: "Registró por OCR",
  respuestasOt: "Registró respuesta del OT",
};

/** «Registró pago · Envió aviso», en el orden de las columnas; «—» si no hay nada. */
export function accionesProductividad(acciones: string[] | undefined): string {
  return METRICAS.map((m) => m.clave as string).filter((c) => acciones?.includes(c)).map((c) => ACCION[c] ?? c).join(" · ") || "—";
}

export type Metrica = Exclude<keyof FilaProductividad, "usuarioId" | "usuario" | "cartasEnviadas">;

/** Las 7 métricas de §6.12 en el orden de la tabla; la primera es la base si el reporte se usa para facturar (§9.3-Q11). */
export const METRICAS: { clave: Metrica; titulo: string }[] = [
  { clave: "gestionados", titulo: "Comparendos gestionados" },
  { clave: "dpEnviados", titulo: "DPs enviados" },
  { clave: "contraventoresAsignados", titulo: "Contraventores asignados" },
  { clave: "pagos", titulo: "Pagos registrados" },
  { clave: "avisosManuales", titulo: "Avisos manuales" },
  { clave: "ocrRegistrados", titulo: "Registrados por OCR" },
  { clave: "respuestasOt", titulo: "Respuestas de OT" },
];

/** Series que se pueden graficar mes a mes. Los pagos se apilan por tipo. */
export const SERIES = [
  { clave: "ingresados", titulo: "Comparendos ingresados", pesos: false },
  { clave: "valorIngresado", titulo: "Valor ingresado", pesos: true },
  { clave: "dpEnviados", titulo: "DPs enviados", pesos: false },
  { clave: "dpFavorables", titulo: "DPs favorables", pesos: false },
  { clave: "ahorro", titulo: "Ahorro", pesos: true },
  { clave: "pagos", titulo: "Pagos registrados por tipo", pesos: false },
] as const;

export type Serie = (typeof SERIES)[number]["clave"];

const MESES = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

/** «2026-10» → «oct 26»; con `conAnio = false`, solo «oct». */
export function etiquetaMes(periodo: string, conAnio = true): string {
  const [anio, mes] = periodo.split("-");
  const m = MESES[Number(mes) - 1] ?? periodo;
  return conAnio ? `${m} ${anio?.slice(2) ?? ""}`.trim() : m;
}

export const nombreMes = (indice: number): string => MESES[indice] ?? "";

/** Valor de una serie en un punto; «pagos» es la suma de CC, PC y BC. Un mes sin datos vale 0. */
export function valorSerie(p: PuntoMensual | null | undefined, serie: Serie): number {
  if (!p) return 0;
  if (serie === "pagos") return p.pagosCc + p.pagosPc + p.pagosBc;
  return p[serie];
}

/** Tasa de éxito como «66,7 %»; sin respuestas, «—». */
export function formatoTasa(tasa: number | null | undefined): string {
  if (tasa === null || tasa === undefined) return "—";
  const v = Math.round(tasa * 1000) / 10;
  return `${String(v).replace(".", ",")} %`;
}

/** Tope «redondo» del eje Y (1, 2, 2,5 o 5 por potencia de 10) para que las marcas sean legibles. */
export function topeEje(maximo: number): number {
  if (!(maximo > 0)) return 1;
  const potencia = 10 ** Math.floor(Math.log10(maximo));
  for (const paso of [1, 2, 2.5, 5, 10]) if (paso * potencia >= maximo) return paso * potencia;
  return 10 * potencia;
}

/** Número corto para el eje: 1.500.000 → «1,5 M»; 12.000 → «12 mil». */
export function numeroCorto(n: number): string {
  const f = (x: number) => String(x).replace(".", ",");
  const r = (x: number) => Math.round(x * 10) / 10;
  // Se sube de escala cuando el redondeo en la escala menor llega a 1.000: 999.950.000 da «1 mil M», no «1000 M»,
  // y 960.000.000 sigue siendo «960 M».
  const a = Math.abs(n);
  if (a >= 1e9 || r(a / 1e6) >= 1000) return `${f(r(n / 1e9))} mil M`;
  if (a >= 1e6 || r(a / 1e3) >= 1000) return `${f(r(n / 1e6))} M`;
  if (a >= 1e3 || r(a) >= 1000) return `${f(r(n / 1e3))} mil`;
  return f(r(n));
}

/** Primer día del mes de una fecha «aaaa-mm-dd» (rango por defecto: el mes en curso, como la API). */
export function inicioDeMes(dia: string): string {
  return `${dia.slice(0, 7)}-01`;
}

/** El rango que acepta la API: desde ≤ hasta y como mucho tres años. Devuelve el mensaje de error o null. */
export function errorRango(desde: string, hasta: string): string | null {
  if (!desde || !hasta) return "Elige las dos fechas del periodo.";
  if (desde > hasta) return "La fecha inicial no puede ser posterior a la final.";
  const dias = (Date.parse(`${hasta}T00:00:00Z`) - Date.parse(`${desde}T00:00:00Z`)) / 86_400_000;
  if (dias > 3 * 366) return "El rango máximo es de tres años.";
  return null;
}

/** Totales de la tabla de productividad por métrica. */
export function totalesProductividad(filas: FilaProductividad[]): Record<Metrica, number> {
  const t = Object.fromEntries(METRICAS.map((m) => [m.clave, 0])) as Record<Metrica, number>;
  for (const f of filas) for (const m of METRICAS) t[m.clave] += f[m.clave];
  return t;
}

// ── Lente de dinero (rediseño de Comparendos, S2: GET /reportes/dinero) ──────────────────────────────────────────────

export interface Monto {
  cantidad: number;
  valor: number;
}

export interface DineroEstado extends Monto {
  estado: "SinNotificar" | "EnTiempo" | "Vencido" | "Caducado" | "Prescrito";
}

export interface DineroOrganismo extends Monto {
  organismoId: string | null;
  nombre: string;
  /** La parte que todavía se puede cobrar (sin notificar, en tiempo o vencido). */
  exigible: number;
}

export interface Frentes {
  proximosAVencer: Monto;
  sinContraventor: Monto;
  rechazadosOt: Monto;
  sinGestion: Monto;
  caducidadInmediata: Monto;
  /** Epic #14971: en cobro coactivo (riesgo de embargo). Opcional mientras la API no lo mande. */
  cobroCoactivo?: Monto;
}

export interface Dinero {
  hoy: string;
  /** Deuda (activo, sin pagar y sin DP favorable) repartida por estado legal. */
  estados: DineroEstado[];
  exigible: Monto;
  noExigible: Monto;
  cobroCoactivo: Monto;
  descuento: { d50: Monto & { ahorroEstimado: number }; d25: Monto & { ahorroEstimado: number } };
  organismos: DineroOrganismo[];
  pagado: { cantidad: number; total: number; cc: number; pc: number; bc: number };
  frentes: Frentes;
  ahorroLogrado: number;
  /** Frente 2: favorables automáticos sin confirmar; no cuentan en la tasa ni en el ahorro de arriba. */
  ahorroPorConfirmar?: number;
  dpPorConfirmar?: number;
  mensual: { periodo: string; valorIngresado: number; pagado: number }[];
}

export interface RespuestaDinero {
  alcance: { empresa: string | null; nit: string | null; desde: string; hasta: string };
  dinero: Dinero;
}

/** Pesos abreviados para las cifras grandes: 3.900.000.000 → «$ 3,9 mil M»; 126.200.000 → «$ 126,2 M». */
export function pesosCorto(valor: number | null | undefined): string {
  if (valor === null || valor === undefined) return "—";
  if (Math.abs(valor) < 1e6) return `$ ${Math.round(valor).toLocaleString("es-CO")}`;
  return `$ ${numeroCorto(valor)}`;
}

/** Un frente de «Para hoy»: lo que se cuenta, a dónde lleva en la bandeja y si es plata que urge o que se recupera. */
export interface DefFrente {
  clave: keyof Frentes;
  titulo: string;
  /** Qué hacer, en una línea. */
  accion: string;
  /** Filtro de la bandeja con las mismas claves de `aQuery`. */
  query: Record<string, string>;
  pendiente?: boolean;
  /** Solo se muestra con el módulo de reportes: sin él no hay de dónde contarlo. */
  soloConDinero?: boolean;
  /** Color de la cifra cuando hay algo (la plata en riesgo). */
  riesgo?: boolean;
}

export const FRENTES: DefFrente[] = [
  { clave: "proximosAVencer", titulo: "Próximos a vencer", accion: "Vencen en 2 días hábiles o menos", query: { rapido: "ProximosAVencer" }, pendiente: true },
  { clave: "caducidadInmediata", titulo: "Caducidad inmediata", accion: "Caducados o por caducar en 30 días, sin DP", query: { juridico: "CaducidadInmediata" } },
  { clave: "sinContraventor", titulo: "Sin contraventor", accion: "Falta el conductor responsable", query: { rapido: "SinContraventor" } },
  // Epic #14971: el riesgo más caro. Lo cuenta FrenteAsync con el mismo filtro de la bandeja.
  { clave: "cobroCoactivo", titulo: "En cobro coactivo", accion: "Con riesgo de embargo", query: { cobroCoactivo: "true" }, soloConDinero: true, riesgo: true },
  { clave: "rechazadosOt", titulo: "Rechazados por el organismo", accion: "El cambio de contraventor no fue aceptado", query: { rapido: "RechazadosOt" }, pendiente: true },
  { clave: "sinGestion", titulo: "Sin gestión", accion: "Nadie ha hecho nada todavía", query: { sinGestion: "true" } },
];

/** Enlace a la bandeja con el filtro del frente (y la empresa del SuperAdmin o el NIT, si los hay). */
export function hrefBandeja(
  query: Record<string, string>,
  extra: { empresa?: string | null; nit?: string | null; origen?: "reportes" | "inicio" } = {},
): string {
  const q = new URLSearchParams(query);
  if (extra.empresa) q.set("empresa", extra.empresa);
  if (extra.nit) q.set("nit", extra.nit);
  // Epic #14971: la bandeja avisa que viene filtrada desde allí (no viaja a la API).
  if (extra.origen) q.set("origen", extra.origen);
  return `/bandeja?${q.toString()}`;
}

/** «noviembre de 2026» o «1 al 19 de noviembre de 2026» según el rango; es el periodo visible de «Pagado» y «Ahorro». */
export function textoPeriodo(desde: string, hasta: string): string {
  const mes = (p: string) => new Intl.DateTimeFormat("es-CO", { month: "long", timeZone: "UTC" }).format(new Date(`${p}T00:00:00Z`));
  const [ad, md, dd] = desde.split("-");
  const [ah, mh, dh] = hasta.split("-");
  if (ad === ah && md === mh) return `${Number(dd)} al ${Number(dh)} de ${mes(hasta)} de ${ah}`;
  return `${Number(dd)} de ${mes(desde)} de ${ad} al ${Number(dh)} de ${mes(hasta)} de ${ah}`;
}

/** `GET /reportes/dinero?partes=inicio`: lo que pinta el Inicio (frentes, descuento y las 4 tarjetas de la franja). */
export interface RespuestaDineroInicio {
  alcance: RespuestaDinero["alcance"];
  dinero: Pick<Dinero, "hoy" | "exigible" | "noExigible" | "descuento" | "pagado" | "frentes" | "ahorroLogrado" | "ahorroPorConfirmar" | "dpPorConfirmar">;
}

/** `GET /reportes/dinero?partes=estados`: solo el reparto por estado (el indicador «Deuda sin pagar» de Reportes). */
export interface RespuestaEstados {
  alcance: RespuestaDinero["alcance"];
  dinero: Pick<Dinero, "hoy" | "estados" | "exigible" | "noExigible">;
}

// ── Lente de operación del Inicio (rediseño R2: GET /comparendos/operacion, con BandejaVer) ──────────────────────────
// Los valores en pesos llegan en null cuando el usuario no tiene el módulo de reportes.

export interface Cifra {
  cantidad: number;
  valor: number | null;
}

export interface Operacion {
  hoy: string;
  conValores: boolean;
  resumen: { pendientes: number; valorPendiente: number | null; vehiculos: number; nuevos30: number; resueltos30: number };
  gestion: { pasos: { estadoProceso: string; cantidad: number }[]; tasaExito: number | null };
  vehiculos: { conTresOMas: number; concentracionDiezPorCiento: number | null; top: { placa: string; cantidad: number; organismos: number; valor: number | null }[] };
  infracciones: { codigo: string; descripcion: string; cantidad: number; valor: number | null }[];
  evitables: { soat: Cifra; tecnicoMecanica: Cifra };
  /** `valor` (Epic #14971): la plata de los que caducan o prescriben ese mes; null sin el módulo de reportes. */
  calendario: { periodo: string; caducan: number; prescriben: number; valor?: number | null }[];
  /** Epic #14971: las 5 placas con más valor pendiente (valor null sin el módulo). */
  placasPorValor?: PlacaValor[];
  antiguedad: { tramo: string; cantidad: number; valor: number | null; desde: string | null; hasta: string | null }[];
  dpPorOrganismo: { organismoId: string | null; nombre: string; enviados: number; favorables: number; respondidos: number; diasPromedio: number | null; cartas?: number }[];
}

export interface RespuestaOperacion {
  empresa: string;
  operacion: Operacion;
  /** Epic #14971: última consulta exitosa a las fuentes de la empresa (ISO); null si nunca hubo. */
  datosAl?: string | null;
}

/** Una placa ordenada por valor pendiente (`PlacaValor` del contrato de la reportería para el gerente). */
export interface PlacaValor {
  placa: string;
  cantidad: number;
  organismos: number;
  valor: number | null;
  /** Con «todas las empresas» (SuperAdmin) la fila es de una empresa; null con una sola. */
  empresaId?: string | null;
  empresa?: string | null;
}

/** Último día de un mes «2027-02» → «2027-02-28». */
export function finDeMes(periodo: string): string {
  const [a, m] = periodo.split("-").map(Number);
  return `${periodo}-${String(new Date(Date.UTC(a, m, 0)).getUTCDate()).padStart(2, "0")}`;
}

/**
 * Rango de un mes del calendario legal en los filtros de la bandeja: lo que caduca (o prescribe) de hoy al fin del mes en
 * el mes en curso, y el mes completo en los demás. Es el mismo corte que cuenta la API (`>= hoy`, pendientes).
 */
export function queryCalendario(periodo: string, hoy: string, tipo: "caducidad" | "prescripcion"): Record<string, string> {
  const primero = `${periodo}-01`;
  return { [`${tipo}Desde`]: hoy > primero ? hoy : primero, [`${tipo}Hasta`]: finDeMes(periodo), pagado: "false" };
}

/**
 * «Actualizado a las 9:42 a. m.» según la última consulta exitosa (`datosAl`), en hora de Colombia. Si no es de hoy dice el
 * día; con más de 7 días avisa que los datos están viejos. Sin `datosAl` no hay nada que decir (null).
 */
export function textoActualizacion(
  datosAl: string | null | undefined,
  ahora: Date = new Date(),
): { texto: string; nota: string | null; viejo: boolean } | null {
  if (!datosAl) return null;
  const fecha = new Date(datosAl);
  if (Number.isNaN(fecha.getTime())) return null;
  const zona = "America/Bogota";
  const hora = new Intl.DateTimeFormat("es-CO", { timeZone: zona, hour: "numeric", minute: "2-digit", hour12: true }).format(fecha).replace(/\s+/g, " ");
  const dia = (d: Date) => new Intl.DateTimeFormat("en-CA", { timeZone: zona, year: "numeric", month: "2-digit", day: "2-digit" }).format(d);
  const dias = Math.floor((Date.parse(`${dia(ahora)}T00:00:00Z`) - Date.parse(`${dia(fecha)}T00:00:00Z`)) / 86_400_000);
  if (dias <= 0) return { texto: `Actualizado a las ${hora}`, nota: null, viejo: false };
  const cuando = new Intl.DateTimeFormat("es-CO", { timeZone: zona, day: "numeric", month: "long" }).format(fecha);
  if (dias <= 7) return { texto: `Actualizado el ${cuando}`, nota: null, viejo: false };
  // Se lee seguido en la franja: «Datos al 10 de noviembre · hace 31 días que no se actualizan».
  return { texto: `Datos al ${cuando}`, nota: `hace ${dias} días que no se actualizan`, viejo: true };
}

/**
 * Pasos del embudo de gestión: la clave de estadoProceso de la bandeja y cómo se dice. «Sin procesar» (y no «Sin
 * gestión») porque es otro filtro que el frente «Sin gestión» de «Para hoy», y así se llama en la bandeja al abrirlo.
 */
export const PASOS_GESTION: Record<string, string> = {
  SinProcesar: "Sin procesar",
  DerechoPeticion: "Con derecho de petición",
  RespuestaDesfavorable: "Respuesta desfavorable",
  RespuestaFavorable: "Respuesta favorable",
  // DP 2.0: el organismo contestó sin resolver lo pedido; se sigue esperando y no cuenta en la tasa de éxito.
  RespuestaSinFondo: "Sin respuesta de fondo",
  // Frente 2: el comparendo dejó de aparecer en la fuente con el DP enviado.
  RespuestaPorConfirmar: "Favorable por confirmar",
};

/**
 * La bandeja de un paso del embudo de gestión. Los «favorable por confirmar» son de comparendos que dejaron de aparecer
 * en la fuente, o sea inactivos: con «solo activos» (lo de siempre) la bandeja se abriría vacía.
 */
export function queryPasoGestion(estadoProceso: string): Record<string, string> {
  return estadoProceso === "RespuestaPorConfirmar" ? { estadoProceso, activos: "todos" } : { estadoProceso };
}

/**
 * Enlace a la bandeja con los comparendos pendientes (activos y sin pagar) de un tramo de antigüedad. El tramo «Sin fecha
 * de imposición» no tiene desde ni hasta y la bandeja no filtra eso: no lleva enlace (null).
 */
export function hrefTramo(t: { desde: string | null; hasta: string | null }, empresa?: string | null, origen?: "inicio" | "reportes"): string | null {
  if (!t.desde && !t.hasta) return null;
  const q: Record<string, string> = { pagado: "false" };
  if (t.desde) q.imposicionDesde = t.desde;
  if (t.hasta) q.imposicionHasta = t.hasta;
  return hrefBandeja(q, { empresa, origen });
}

// ── Inicio del SuperAdmin (GET /admin/resumen) ──────────────────────────────────────────────────────────────────────

export interface ResumenPlataforma {
  hoy: string;
  empresas: { total: number; activas: number; pendientes: number; inactivas: number };
  ingesta24h: { consultas: number; conError: number; empresasConError: number };
  correosFallidos7d: number;
  /** Desde qué día (Colombia) cuenta los correos fallidos: el mismo `desde` del enlace a /mensajes. */
  correosDesde: string;
  necesitanAlgo: { empresaId: string; nombre: string; motivos: string[] }[];
}

/** `GET /admin/resumen?partes=impacto` (R4): lo que FLIT ayudó a hacer a todas las empresas en el año en curso. */
export interface ImpactoPlataforma {
  anio: number;
  desde: string;
  hasta: string;
  ahorroLogrado: number;
  /** Frente 2: favorables automáticos sin confirmar; no cuentan en la tasa ni en el ahorro de arriba. */
  ahorroPorConfirmar?: number;
  dpPorConfirmar?: number;
  /** tasa: favorables sobre lo respondido en el año (la «tasa de éxito» del dashboard); null sin respuestas. */
  dp: { enviados: number; favorables: number; tasa: number | null; porConfirmar?: number };
  comparendosGestionados: number;
  avisosEnviados: number;
  cambiosContraventor: { solicitados: number; aceptados: number };
  topEmpresas: { empresaId: string; nombre: string; ahorro: number; dpFavorables: number }[];
}

/** Frente 2: «+3 por confirmar» (vacío si no hay ninguno). */
export function textoPorConfirmar(cantidad: number | null | undefined): string {
  return cantidad && cantidad > 0 ? `+${cantidad.toLocaleString("es-CO")} por confirmar` : "";
}

/** Frente 2: el ahorro que falta confirmar, para el pie de una tarjeta («+ $633 mil por confirmar»); vacío si es 0. */
export function ahorroPorConfirmarCorto(valor: number | null | undefined): string {
  return valor && valor > 0 ? `+ ${pesosCorto(valor)} por confirmar` : "";
}
