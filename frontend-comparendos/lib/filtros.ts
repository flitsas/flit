// Filtros de la bandeja (§7.1) y su traducción a la query de GET /comparendos. Lógica pura y probada.
import type { Query } from "@/lib/api";
import { CAMBIO_CONTRAVENTOR, ESTADO_LEGAL, ESTADO_PROCESO, ETAPA_SIMIT, FUENTE, ULTIMO_AVISO, VENTANA_DESCUENTO, type Etiqueta } from "@/lib/etiquetas";
import { formatoFecha } from "@/lib/format/date";

/** «Radar» no está en la barra: llega desde el KPI del dashboard (§7.8). */
export type FiltroRapido = "ProximosAVencer" | "SinContraventor" | "RechazadosOt" | "Radar";
export type FiltroJuridico = "CaducidadInmediata" | "NoImpugnables" | "C038";
export type TriEstado = "" | "true" | "false";

/** HU #13868: los filtros de lista que admiten «no es». */
export type CampoNegable = "nits" | "placas" | "numeros" | "organismos" | "estadoProceso" | "ultimoAviso" | "cambioContraventor" | "fuente";

export interface FiltrosBandeja {
  /** HU #13870: la caja de búsqueda; busca dentro del número o de la placa. */
  buscar: string;
  nits: string[];
  /** HU #13868: listas pegadas desde Excel; coinciden completas. */
  placas: string[];
  numeros: string[];
  organismos: string[];
  imposicionDesde: string;
  imposicionHasta: string;
  notificacionDesde: string;
  notificacionHasta: string;
  registroDesde: string;
  registroHasta: string;
  estadoLegal: string[];
  /** Frente 7: Descuento50, Descuento25 o SinDescuento; lo eligen las tarjetas de la bandeja. */
  ventanaDescuento: string[];
  /** Frente 7: Comparendo, Multa o CobroCoactivo. */
  etapaSimit: string[];
  estadoProceso: string[];
  ultimoAviso: string[];
  cambioContraventor: string[];
  fuente: string[];
  conContraventor: TriEstado;
  pagado: TriEstado;
  conDp: TriEstado;
  /** Sentido de la respuesta del OT al DP (§7.1): Favorable, Desfavorable o SinRespuesta. */
  resultadoDp: "" | "Favorable" | "PorConfirmar" | "Desfavorable" | "SinFondo" | "SinRespuesta";
  activos: "activos" | "inactivos" | "todos";
  cobroCoactivo: TriEstado;
  sinGestion: boolean;
  sinRespuestaFueraDePlazo: boolean;
  rapido: FiltroRapido | null;
  juridico: FiltroJuridico | null;
  /** Los filtros de lista pedidos con «no es». */
  negar: CampoNegable[];
  // Epic #14971: filtros que llegan desde las cifras de Reportes y del Inicio. No están en el menú: se ven como etiquetas.
  /** Detectados por cámara (`true`) o no (`false`); el valor vacío en la fuente cuenta como cámara. */
  fotomulta: TriEstado;
  /** Códigos de infracción exactos (D02, C35…). */
  codigoInfraccion: string[];
  caducidadDesde: string;
  caducidadHasta: string;
  prescripcionDesde: string;
  prescripcionHasta: string;
  /** Código de la tipología del derecho de petición. */
  tipologia: string;
  /** Id de un comparendo: trae los del mismo conductor sin que su documento viaje en la URL. */
  mismoConductorQue: string;
  /** Excluye los que tienen DP respondido favorable (la deuda activa de Reportes). */
  sinDpFavorable: boolean;
}

export const FILTROS_VACIOS: FiltrosBandeja = {
  buscar: "",
  nits: [],
  placas: [],
  numeros: [],
  organismos: [],
  imposicionDesde: "",
  imposicionHasta: "",
  notificacionDesde: "",
  notificacionHasta: "",
  registroDesde: "",
  registroHasta: "",
  estadoLegal: [],
  ventanaDescuento: [],
  etapaSimit: [],
  estadoProceso: [],
  ultimoAviso: [],
  cambioContraventor: [],
  fuente: [],
  conContraventor: "",
  pagado: "",
  conDp: "",
  resultadoDp: "",
  activos: "activos",
  cobroCoactivo: "",
  sinGestion: false,
  sinRespuestaFueraDePlazo: false,
  rapido: null,
  juridico: null,
  negar: [],
  fotomulta: "",
  codigoInfraccion: [],
  caducidadDesde: "",
  caducidadHasta: "",
  prescripcionDesde: "",
  prescripcionHasta: "",
  tipologia: "",
  mismoConductorQue: "",
  sinDpFavorable: false,
};

const CAMPOS_REPORTES = [
  "fotomulta",
  "codigoInfraccion",
  "caducidadDesde",
  "caducidadHasta",
  "prescripcionDesde",
  "prescripcionHasta",
  "tipologia",
  "mismoConductorQue",
  "sinDpFavorable",
] as const;

/** Los filtros que solo llegan desde Reportes o el Inicio; el «Limpiar» del menú no los toca porque no están en él. */
export function filtrosDeReportes(f: FiltrosBandeja): Pick<FiltrosBandeja, (typeof CAMPOS_REPORTES)[number]> {
  return Object.fromEntries(CAMPOS_REPORTES.map((c) => [c, f[c]])) as Pick<FiltrosBandeja, (typeof CAMPOS_REPORTES)[number]>;
}

const NEGABLES: CampoNegable[] = ["nits", "placas", "numeros", "organismos", "estadoProceso", "ultimoAviso", "cambioContraventor", "fuente"];

/** Query de la API: solo lo que tiene valor; las listas viajan separadas por comas. */
export function aQuery(f: FiltrosBandeja, extra: Query = {}): Query {
  const lista = (v: string[]) => (v.length > 0 ? v.join(",") : undefined);
  const texto = (v: string) => (v.trim() ? v.trim() : undefined);
  return {
    buscar: texto(f.buscar),
    nits: lista(f.nits),
    placas: lista(f.placas),
    numeros: lista(f.numeros),
    organismos: lista(f.organismos),
    imposicionDesde: texto(f.imposicionDesde),
    imposicionHasta: texto(f.imposicionHasta),
    notificacionDesde: texto(f.notificacionDesde),
    notificacionHasta: texto(f.notificacionHasta),
    registroDesde: texto(f.registroDesde),
    registroHasta: texto(f.registroHasta),
    estadoLegal: lista(f.estadoLegal),
    ventanaDescuento: lista(f.ventanaDescuento),
    etapaSimit: lista(f.etapaSimit),
    estadoProceso: lista(f.estadoProceso),
    ultimoAviso: lista(f.ultimoAviso),
    cambioContraventor: lista(f.cambioContraventor),
    fuente: lista(f.fuente),
    conContraventor: f.conContraventor || undefined,
    pagado: f.pagado || undefined,
    conDp: f.conDp || undefined,
    resultadoDp: f.resultadoDp || undefined,
    activos: f.activos === "activos" ? undefined : f.activos,
    cobroCoactivo: f.cobroCoactivo || undefined,
    sinGestion: f.sinGestion ? true : undefined,
    sinRespuestaFueraDePlazo: f.sinRespuestaFueraDePlazo ? true : undefined,
    rapido: f.rapido ?? undefined,
    juridico: f.juridico ?? undefined,
    // «no es» solo de las listas que tienen valores: sin valores no hay nada que negar.
    negar: lista(NEGABLES.filter((c) => f.negar.includes(c) && f[c].length > 0)),
    fotomulta: f.fotomulta || undefined,
    codigoInfraccion: lista(f.codigoInfraccion),
    caducidadDesde: texto(f.caducidadDesde),
    caducidadHasta: texto(f.caducidadHasta),
    prescripcionDesde: texto(f.prescripcionDesde),
    prescripcionHasta: texto(f.prescripcionHasta),
    tipologia: texto(f.tipologia),
    mismoConductorQue: texto(f.mismoConductorQue),
    sinDpFavorable: f.sinDpFavorable ? true : undefined,
    ...extra,
  };
}

/**
 * Cuántos filtros del menú «Filtros» están aplicados (para el botón «Filtros (N)»). La búsqueda, el estado legal y la
 * búsqueda rápida van aparte, y «Activos» no cuenta porque viene de fábrica; solo cuenta «Solo inactivos».
 */
export function contarFiltros(f: FiltrosBandeja): number {
  let n = 0;
  for (const v of [f.nits, f.placas, f.numeros, f.organismos, f.estadoProceso, f.etapaSimit, f.ultimoAviso, f.cambioContraventor, f.fuente]) if (v.length) n++;
  for (const v of [f.conContraventor, f.pagado, f.conDp, f.resultadoDp, f.cobroCoactivo]) if (v) n++;
  if (f.sinRespuestaFueraDePlazo) n++;
  if (f.imposicionDesde || f.imposicionHasta) n++;
  if (f.notificacionDesde || f.notificacionHasta) n++;
  if (f.registroDesde || f.registroHasta) n++;
  // «Activos e inactivos» es no filtrar: no cuenta, igual que no tiene etiqueta.
  if (f.activos === "inactivos") n++;
  return n;
}

/** Una lista pegada desde Excel (una por línea, o separadas por comas, punto y coma o espacios), sin repetidos. */
export function leerLista(texto: string): string[] {
  return [...new Set(texto.split(/[\s,;]+/).map((v) => v.trim().toUpperCase()).filter(Boolean))];
}

/** Lo que se ve en cada etiqueta de la tira y en el resumen de cada campo del menú. */
export type ClaveEtiqueta =
  | "rapido" | "juridico" | "sinGestion" | "estadoLegal" | "ventanaDescuento" | "etapaSimit" | "activos" | CampoNegable
  | "imposicion" | "notificacion" | "registro" | "conContraventor" | "pagado" | "conDp" | "resultadoDp" | "cobroCoactivo"
  | "sinRespuestaFueraDePlazo" | "fotomulta" | "codigoInfraccion" | "caducidad" | "prescripcion" | "tipologia" | "mismoConductorQue" | "sinDpFavorable";

export interface EtiquetaFiltro {
  clave: ClaveEtiqueta;
  texto: string;
  /** «Activos»: viene puesto de fábrica (borde punteado), pero se quita igual que los demás. */
  porDefecto?: boolean;
}

export const NOMBRE_CAMPO: Record<ClaveEtiqueta, string> = {
  rapido: "Búsqueda rápida",
  juridico: "Filtro jurídico",
  sinGestion: "Sin gestión",
  sinRespuestaFueraDePlazo: "Sin respuesta fuera de plazo",
  estadoLegal: "Plazo legal",
  ventanaDescuento: "Ventana de descuento",
  etapaSimit: "Etapa en SIMIT",
  activos: "Activos / inactivos",
  nits: "NIT del propietario",
  placas: "Placa",
  numeros: "Número de comparendo",
  organismos: "Organismo de tránsito",
  estadoProceso: "Estado del proceso",
  ultimoAviso: "Último aviso",
  cambioContraventor: "Cambio de contraventor",
  fuente: "Fuente",
  imposicion: "Fecha de imposición",
  notificacion: "Fecha de notificación",
  registro: "Fecha de registro",
  conContraventor: "Contraventor",
  pagado: "Pago",
  conDp: "Derecho de petición",
  resultadoDp: "Resultado del DP",
  cobroCoactivo: "Cobro coactivo",
  fotomulta: "Detección",
  codigoInfraccion: "Código de infracción",
  caducidad: "Fecha de caducidad",
  prescripcion: "Fecha de prescripción",
  tipologia: "Tipología del DP",
  mismoConductorQue: "Conductor",
  sinDpFavorable: "Sin DP favorable",
};

export const TEXTO_RAPIDO: Record<FiltroRapido, string> = {
  ProximosAVencer: "Próximos a vencer",
  SinContraventor: "Sin contraventor (manual)",
  RechazadosOt: "Rechazados por OT",
  Radar: "Radar de vencimientos (7 días hábiles)",
};
export const TEXTO_JURIDICO: Record<FiltroJuridico, string> = { CaducidadInmediata: "Caducidad inmediata", NoImpugnables: "No impugnables", C038: "C-038" };
export const TEXTO_RESULTADO_DP: Record<string, string> = { Favorable: "Favorable", PorConfirmar: "Favorable por confirmar", Desfavorable: "Desfavorable", SinFondo: "Sin respuesta de fondo", SinRespuesta: "Esperando respuesta" };
/** Lo que dice cada opción de los filtros de sí o no. */
export const TEXTO_TRI: Record<"conContraventor" | "pagado" | "conDp" | "cobroCoactivo", { si: string; no: string }> = {
  conContraventor: { si: "Con contraventor", no: "Sin contraventor" },
  pagado: { si: "Pagados", no: "Sin pago" },
  conDp: { si: "Con derecho de petición", no: "Sin derecho de petición" },
  cobroCoactivo: { si: "En cobro coactivo", no: "Sin cobro coactivo" },
};

/** Frente 7: las etapas en SIMIT que ofrece el filtro, en el orden del proceso. */
export const OPCIONES_ETAPA_SIMIT = Object.entries(ETAPA_SIMIT).map(([valor, e]) => ({ valor, texto: e.texto }));

/** Los valores de cada lista de estados, con su texto. */
export const OPCIONES_LISTA: Record<"estadoProceso" | "ultimoAviso" | "cambioContraventor" | "fuente", Record<string, Etiqueta>> = {
  estadoProceso: ESTADO_PROCESO,
  ultimoAviso: ULTIMO_AVISO,
  cambioContraventor: CAMBIO_CONTRAVENTOR,
  fuente: Object.fromEntries(Object.entries(FUENTE).filter(([k]) => k !== "MigracionV1")),
};

/** «enero de 2027» si el rango es un mes calendario completo (los enlaces del calendario legal); si no, null. */
function mesCompleto(desde: string, hasta: string): string | null {
  if (!desde || !hasta || desde.slice(0, 7) !== hasta.slice(0, 7) || !desde.endsWith("-01")) return null;
  const [a, m] = desde.split("-").map(Number);
  const ultimo = new Date(Date.UTC(a, m, 0)).getUTCDate();
  if (Number(hasta.slice(8)) !== ultimo) return null;
  return new Intl.DateTimeFormat("es-CO", { month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(`${desde}T00:00:00Z`));
}

function rangoTexto(desde: string, hasta: string): string {
  if (desde && hasta) return `${formatoFecha(desde)} a ${formatoFecha(hasta)}`;
  return desde ? `desde ${formatoFecha(desde)}` : `hasta ${formatoFecha(hasta)}`;
}

/**
 * Las etiquetas de lo aplicado, en el orden de la pantalla: búsqueda rápida, estado legal, «Activos» y lo del menú.
 * `nombres` traduce los ids de NIT y organismo; con más de dos valores la etiqueta dice cuántos son.
 */
export function etiquetasAplicadas(f: FiltrosBandeja, nombres: Record<string, string> = {}): EtiquetaFiltro[] {
  const r: EtiquetaFiltro[] = [];
  const lista = (clave: CampoNegable, valores: string[], texto: (v: string) => string = (v) => nombres[v] ?? v) => {
    if (!valores.length) return;
    const cuales = valores.length > 2 ? `${valores.length} valores` : valores.map(texto).join(", ");
    r.push({ clave, texto: `${NOMBRE_CAMPO[clave]} ${f.negar.includes(clave) ? "no es" : "es"} ${cuales}` });
  };
  const de = (mapa: Record<string, Etiqueta>) => (v: string) => mapa[v]?.texto ?? v;
  if (f.rapido) r.push({ clave: "rapido", texto: TEXTO_RAPIDO[f.rapido] });
  if (f.juridico) r.push({ clave: "juridico", texto: TEXTO_JURIDICO[f.juridico] });
  if (f.sinGestion) r.push({ clave: "sinGestion", texto: "Sin gestión" });
  if (f.estadoLegal.length) {
    // Caducado y Prescrito son el «Plazo legal» de la bandeja; «Sin notificación» (enlace del reporte) es el estado legal.
    const soloPlazo = f.estadoLegal.every((v) => v === "Caducado" || v === "Prescrito");
    r.push({ clave: "estadoLegal", texto: `${soloPlazo ? "Plazo legal" : "Estado legal"}: ${f.estadoLegal.map(de(ESTADO_LEGAL)).join(", ")}` });
  }
  if (f.ventanaDescuento.length) r.push({ clave: "ventanaDescuento", texto: `Ventana de descuento: ${f.ventanaDescuento.map(de(VENTANA_DESCUENTO)).join(", ")}` });
  if (f.etapaSimit.length) r.push({ clave: "etapaSimit", texto: `Etapa en SIMIT: ${f.etapaSimit.map(de(ETAPA_SIMIT)).join(", ")}` });
  if (f.activos === "activos") r.push({ clave: "activos", texto: "Activos", porDefecto: true });
  else if (f.activos === "inactivos") r.push({ clave: "activos", texto: "Solo inactivos" });
  lista("numeros", f.numeros);
  lista("organismos", f.organismos);
  lista("estadoProceso", f.estadoProceso, de(ESTADO_PROCESO));
  lista("fuente", f.fuente, de(FUENTE));
  if (f.cobroCoactivo) r.push({ clave: "cobroCoactivo", texto: TEXTO_TRI.cobroCoactivo[f.cobroCoactivo === "true" ? "si" : "no"] });
  lista("placas", f.placas);
  lista("nits", f.nits);
  for (const [clave, titulo, desde, hasta] of [
    ["imposicion", "Imposición", f.imposicionDesde, f.imposicionHasta],
    ["notificacion", "Notificación", f.notificacionDesde, f.notificacionHasta],
    ["registro", "Registro", f.registroDesde, f.registroHasta],
  ] as const) {
    if (desde || hasta) r.push({ clave, texto: `${titulo}: ${rangoTexto(desde, hasta)}` });
  }
  if (f.conContraventor) r.push({ clave: "conContraventor", texto: TEXTO_TRI.conContraventor[f.conContraventor === "true" ? "si" : "no"] });
  lista("cambioContraventor", f.cambioContraventor, de(CAMBIO_CONTRAVENTOR));
  lista("ultimoAviso", f.ultimoAviso, de(ULTIMO_AVISO));
  if (f.conDp) r.push({ clave: "conDp", texto: TEXTO_TRI.conDp[f.conDp === "true" ? "si" : "no"] });
  if (f.sinRespuestaFueraDePlazo) r.push({ clave: "sinRespuestaFueraDePlazo", texto: "Sin respuesta fuera de plazo" });
  if (f.resultadoDp) r.push({ clave: "resultadoDp", texto: `Resultado del DP: ${TEXTO_RESULTADO_DP[f.resultadoDp]}` });
  if (f.pagado) r.push({ clave: "pagado", texto: TEXTO_TRI.pagado[f.pagado === "true" ? "si" : "no"] });
  // Epic #14971: lo que llega desde Reportes. Textos cortos: la etiqueta no parte línea y debe caber en 360 px.
  if (f.fotomulta) r.push({ clave: "fotomulta", texto: f.fotomulta === "true" ? "Detectados por cámara" : "No detectados por cámara" });
  if (f.codigoInfraccion.length) {
    const cuales = f.codigoInfraccion.length > 3 ? `${f.codigoInfraccion.length} códigos` : f.codigoInfraccion.join(", ");
    r.push({ clave: "codigoInfraccion", texto: `Infracción ${cuales}` });
  }
  if (f.caducidadDesde || f.caducidadHasta) {
    const mes = mesCompleto(f.caducidadDesde, f.caducidadHasta);
    r.push({ clave: "caducidad", texto: mes ? `Caduca en ${mes}` : `Caduca: ${rangoTexto(f.caducidadDesde, f.caducidadHasta)}` });
  }
  if (f.prescripcionDesde || f.prescripcionHasta) {
    const mes = mesCompleto(f.prescripcionDesde, f.prescripcionHasta);
    r.push({ clave: "prescripcion", texto: mes ? `Prescribe en ${mes}` : `Prescribe: ${rangoTexto(f.prescripcionDesde, f.prescripcionHasta)}` });
  }
  if (f.tipologia) r.push({ clave: "tipologia", texto: `Tipología ${f.tipologia}` });
  // El documento no se muestra: la etiqueta solo dice que es el mismo conductor.
  if (f.mismoConductorQue) r.push({ clave: "mismoConductorQue", texto: "Mismo conductor" });
  if (f.sinDpFavorable) r.push({ clave: "sinDpFavorable", texto: "Sin DP favorable" });
  return r;
}

/** Quita el filtro de una etiqueta. Quitar «Activos» deja ver activos e inactivos. */
export function quitarEtiqueta(f: FiltrosBandeja, clave: ClaveEtiqueta): FiltrosBandeja {
  const sinNegar = (c: CampoNegable) => f.negar.filter((x) => x !== c);
  switch (clave) {
    case "rapido":
      return { ...f, rapido: null };
    case "juridico":
      return { ...f, juridico: null };
    case "sinGestion":
      return { ...f, sinGestion: false };
    case "estadoLegal":
      return { ...f, estadoLegal: [] };
    case "ventanaDescuento":
      return { ...f, ventanaDescuento: [] };
    case "etapaSimit":
      return { ...f, etapaSimit: [] };
    case "activos":
      return { ...f, activos: "todos" };
    case "imposicion":
      return { ...f, imposicionDesde: "", imposicionHasta: "" };
    case "notificacion":
      return { ...f, notificacionDesde: "", notificacionHasta: "" };
    case "registro":
      return { ...f, registroDesde: "", registroHasta: "" };
    case "caducidad":
      return { ...f, caducidadDesde: "", caducidadHasta: "" };
    case "prescripcion":
      return { ...f, prescripcionDesde: "", prescripcionHasta: "" };
    case "fotomulta":
    case "tipologia":
    case "mismoConductorQue":
      return { ...f, [clave]: "" };
    case "codigoInfraccion":
      return { ...f, codigoInfraccion: [] };
    case "sinRespuestaFueraDePlazo":
    case "sinDpFavorable":
      return { ...f, [clave]: false };
    case "conContraventor":
    case "pagado":
    case "conDp":
    case "resultadoDp":
    case "cobroCoactivo":
      return { ...f, [clave]: "" };
    default:
      return { ...f, [clave]: [], negar: sinNegar(clave) };
  }
}

/** «Mostrando 26–50 de 300» del pie de las tablas paginadas en servidor. */
export function resumenPagina(pagina: number, tamano: number, mostradas: number, total: number, sustantivo = "registros"): string {
  if (total === 0) return `Sin ${sustantivo} que mostrar`;
  const desde = (pagina - 1) * tamano + 1;
  return `Mostrando ${desde}–${desde + mostradas - 1} de ${total}`;
}

/** Lo que la bandeja guarda en su URL además de los filtros: al volver del detalle queda igual (rediseño S1). */
export interface VistaBandeja {
  orden: string;
  descendente: boolean;
  pagina: number;
  tamano: number;
  /** Empresa elegida por el SuperAdmin. */
  empresa: string | null;
  /**
   * Epic #14971: de dónde viene el enlace («reportes» o «inicio»). La bandeja dice que viene filtrada desde allí mientras
   * nadie cambie los filtros; al cambiarlos, el número ya no es el de la cifra y el aviso se va.
   */
  origen?: OrigenBandeja | null;
}

export type OrigenBandeja = "reportes" | "inicio";

export const VISTA_POR_DEFECTO: VistaBandeja = { orden: "", descendente: false, pagina: 1, tamano: 50, empresa: null };

const ORDENES_VALIDOS = ["valor", "imposicion", "notificacion", "actividad", "numero"];
const TAMANOS_VALIDOS = [10, 20, 30, 50];
const RAPIDOS: FiltroRapido[] = ["ProximosAVencer", "SinContraventor", "RechazadosOt", "Radar"];
const JURIDICOS: FiltroJuridico[] = ["CaducidadInmediata", "NoImpugnables", "C038"];
export const RESULTADOS_DP = ["Favorable", "PorConfirmar", "Desfavorable", "SinFondo", "SinRespuesta"] as const;
/**
 * Frente 7: la bandeja ya no rotula «Vencido» ni «En tiempo» (confundían el plazo para defenderse con el descuento). Un enlace
 * viejo con `estadoLegal=Vencido` o `EnTiempo` se ignora. «Sin notificación» se conserva: el reporte del gerente enlaza con
 * él y, sin filtro, abriría toda la bandeja.
 */
const ESTADOS_LEGALES_VIGENTES = ["SinNotificar", "Caducado", "Prescrito"];
const FECHA = /^\d{4}-\d{2}-\d{2}$/;
const CODIGO = /^[A-Za-z0-9]{1,10}$/;
const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * Filtros y vista de la bandeja como parámetros de la URL: solo lo que difiere de fábrica, con las mismas claves que la
 * query de la API. Una bandeja recién abierta deja la URL limpia.
 */
export function filtrosAParams(f: FiltrosBandeja, vista: VistaBandeja = VISTA_POR_DEFECTO): URLSearchParams {
  const p = new URLSearchParams();
  for (const [clave, valor] of Object.entries(aQuery(f))) {
    if (valor !== undefined && valor !== null && valor !== "") p.set(clave, String(valor));
  }
  if (vista.empresa) p.set("empresa", vista.empresa);
  if (vista.orden) p.set("orden", vista.orden);
  if (vista.orden && vista.descendente) p.set("descendente", "true");
  if (vista.pagina > 1) p.set("pagina", String(vista.pagina));
  if (vista.tamano !== VISTA_POR_DEFECTO.tamano) p.set("tamano", String(vista.tamano));
  if (vista.origen) p.set("origen", vista.origen);
  return p;
}

/** Lector mínimo de la URL (sirve igual con `URLSearchParams` y con `useSearchParams` de Next). */
export interface LectorParams {
  get(clave: string): string | null;
}

/**
 * La inversa de {@link filtrosAParams}. Lo que no se reconoce se ignora (un enlace viejo o editado a mano no rompe la
 * bandeja). Acepta también lo que mandan el dashboard y Reportes: `?nit=` (uno solo) y `?rapido=Radar`.
 */
export function filtrosDeParams(p: LectorParams): { filtros: FiltrosBandeja; vista: VistaBandeja } {
  const lista = (clave: string) => (p.get(clave) ?? "").split(",").map((v) => v.trim()).filter(Boolean);
  const deCatalogo = (clave: string, catalogo: Record<string, unknown>) => lista(clave).filter((v) => v in catalogo);
  const uno = <T extends string>(clave: string, validos: readonly T[]): T | null => {
    const v = p.get(clave);
    return v && (validos as readonly string[]).includes(v) ? (v as T) : null;
  };
  const tri = (clave: string): TriEstado => uno(clave, ["true", "false"] as const) ?? "";
  const fecha = (clave: string) => {
    const v = p.get(clave) ?? "";
    return FECHA.test(v) ? v : "";
  };
  const nitSuelto = p.get("nit");
  const activos = uno("activos", ["inactivos", "todos"] as const) ?? "activos";
  const filtros: FiltrosBandeja = {
    buscar: (p.get("buscar") ?? "").trim(),
    nits: [...new Set([...lista("nits"), ...(nitSuelto ? [nitSuelto] : [])])],
    placas: lista("placas"),
    numeros: lista("numeros"),
    organismos: lista("organismos"),
    imposicionDesde: fecha("imposicionDesde"),
    imposicionHasta: fecha("imposicionHasta"),
    notificacionDesde: fecha("notificacionDesde"),
    notificacionHasta: fecha("notificacionHasta"),
    registroDesde: fecha("registroDesde"),
    registroHasta: fecha("registroHasta"),
    estadoLegal: lista("estadoLegal").filter((v) => ESTADOS_LEGALES_VIGENTES.includes(v)),
    ventanaDescuento: deCatalogo("ventanaDescuento", VENTANA_DESCUENTO),
    etapaSimit: deCatalogo("etapaSimit", ETAPA_SIMIT),
    estadoProceso: deCatalogo("estadoProceso", ESTADO_PROCESO),
    ultimoAviso: deCatalogo("ultimoAviso", ULTIMO_AVISO),
    cambioContraventor: deCatalogo("cambioContraventor", CAMBIO_CONTRAVENTOR),
    fuente: deCatalogo("fuente", FUENTE),
    conContraventor: tri("conContraventor"),
    pagado: tri("pagado"),
    conDp: tri("conDp"),
    resultadoDp: uno("resultadoDp", RESULTADOS_DP) ?? "",
    activos,
    cobroCoactivo: tri("cobroCoactivo"),
    sinGestion: p.get("sinGestion") === "true",
    sinRespuestaFueraDePlazo: p.get("sinRespuestaFueraDePlazo") === "true",
    rapido: uno("rapido", RAPIDOS),
    juridico: uno("juridico", JURIDICOS),
    negar: lista("negar").filter((c): c is CampoNegable => (NEGABLES as string[]).includes(c)),
    fotomulta: tri("fotomulta"),
    codigoInfraccion: [...new Set(lista("codigoInfraccion").filter((v) => CODIGO.test(v)).map((v) => v.toUpperCase()))],
    caducidadDesde: fecha("caducidadDesde"),
    caducidadHasta: fecha("caducidadHasta"),
    prescripcionDesde: fecha("prescripcionDesde"),
    prescripcionHasta: fecha("prescripcionHasta"),
    tipologia: CODIGO.test(p.get("tipologia") ?? "") ? (p.get("tipologia") as string).toUpperCase() : "",
    mismoConductorQue: GUID.test(p.get("mismoConductorQue") ?? "") ? (p.get("mismoConductorQue") as string).toLowerCase() : "",
    sinDpFavorable: p.get("sinDpFavorable") === "true",
  };
  const pagina = Number(p.get("pagina"));
  const tamano = Number(p.get("tamano"));
  const orden = uno("orden", ORDENES_VALIDOS) ?? "";
  const vista: VistaBandeja = {
    orden,
    descendente: !!orden && p.get("descendente") === "true",
    pagina: Number.isInteger(pagina) && pagina > 1 ? pagina : 1,
    tamano: TAMANOS_VALIDOS.includes(tamano) ? tamano : VISTA_POR_DEFECTO.tamano,
    empresa: p.get("empresa") || null,
  };
  // Solo cuando llega: una bandeja abierta a mano no lleva la clave (y sigue siendo igual a la de fábrica).
  const origen = uno("origen", ["reportes", "inicio"] as const);
  if (origen) vista.origen = origen;
  return { filtros, vista };
}

/**
 * Frente 2: elegir «Resultado del DP». Un DP por confirmar es de un comparendo que dejó de aparecer en la fuente, o sea
 * inactivo: con «solo activos» (lo de siempre) no saldría ninguno, así que se piden activos e inactivos. Si la gestora
 * ya eligió «solo inactivos» o «todos», se respeta.
 */
export function elegirResultadoDp(f: FiltrosBandeja, v: FiltrosBandeja["resultadoDp"]): FiltrosBandeja {
  return { ...f, resultadoDp: v, ...(v === "PorConfirmar" && f.activos === "activos" ? { activos: "todos" as const } : {}) };
}
