/**
 * Control del activo: el riesgo de cada vehículo para la empresa propietaria y la lectura de los archivos con los
 * datos del activo, los mantenimientos y los siniestros. Es lógica pura: la usan el servidor y el navegador.
 */
import { valorDeCelda } from "./impuestos";
import { AVISO_DIAS, PLACA, TITULO_PLACA, fechaDeCelda, limpia } from "./vencimientos";

export const ESTADOS_ACTIVO = ["activo", "por_aclarar", "vendido", "traspasado", "baja"] as const;
export type EstadoActivo = (typeof ESTADOS_ACTIVO)[number];
export const ESTADO_ACTIVO_TEXTO: Record<EstadoActivo, string> = {
  activo: "En la flota", por_aclarar: "Por aclarar", vendido: "Vendido", traspasado: "Traspasado a otra sociedad", baja: "Dado de baja",
};
/** Estados con los que el vehículo ya no es de la empresa: no se le calcula riesgo de documentos. */
export const FUERA_DEL_INVENTARIO: readonly EstadoActivo[] = ["vendido", "traspasado", "baja"];

export const TIPOS_SINIESTRO = ["solo_danos", "heridos_leves", "heridos_graves", "fatalidad", "hurto", "otro"] as const;
export type TipoSiniestro = (typeof TIPOS_SINIESTRO)[number];
export const TIPO_SINIESTRO_TEXTO: Record<TipoSiniestro, string> = {
  solo_danos: "Solo daños", heridos_leves: "Con heridos leves", heridos_graves: "Con heridos graves", fatalidad: "Con víctimas fatales", hurto: "Hurto", otro: "Otro",
};
export const SINIESTRO_GRAVE: readonly TipoSiniestro[] = ["heridos_graves", "fatalidad", "hurto"];
export const RECLAMOS = ["sin_reclamo", "en_tramite", "pagado", "negado"] as const;
export const RECLAMO_TEXTO: Record<(typeof RECLAMOS)[number], string> = { sin_reclamo: "Sin reclamación", en_tramite: "Reclamación en trámite", pagado: "Indemnización pagada", negado: "Reclamación negada" };
export const ORIGENES_SINIESTRO = ["locatario", "aseguradora", "empresa"] as const;
export const ORIGEN_SINIESTRO_TEXTO: Record<(typeof ORIGENES_SINIESTRO)[number], string> = { locatario: "Lo reportó el locatario", aseguradora: "Lo reportó la aseguradora", empresa: "Lo registró la empresa" };
export const TIPOS_MANTENIMIENTO = ["preventivo", "correctivo"] as const;

export type Nivel = "alto" | "medio" | "bajo";
export const MOTIVOS = {
  sin_conciliar: "Ya no figura a nombre de la empresa y no se ha conciliado",
  soat_vencido: "Seguro obligatorio vencido",
  rtm_vencida: "Revisión técnico-mecánica vencida",
  cobro_coactivo: "Comparendos en cobro coactivo",
  impuesto_cobro: "Impuesto vehicular en cobro coactivo",
  siniestro_grave: "Siniestro grave en los últimos 12 meses",
  por_aclarar: "Situación en el inventario por aclarar",
  soat_por_vencer: "Seguro obligatorio por vencer",
  rtm_por_vencer: "Revisión técnico-mecánica por vencer",
  sin_contrato: "Sin contrato vigente cargado",
  pendientes: "Comparendos pendientes",
  impuesto_mora: "Impuesto vehicular en mora",
  siniestros: "Siniestros en los últimos 12 meses",
  fuera_con_pendientes: "Salió del inventario con comparendos pendientes",
} as const;
export type ClaveMotivo = keyof typeof MOTIVOS;
export const CLAVES_MOTIVO = Object.keys(MOTIVOS) as ClaveMotivo[];
export type Motivo = { clave: ClaveMotivo; nivel: Exclude<Nivel, "bajo">; texto: string };
export type DatosRiesgo = {
  estado: EstadoActivo;
  otroPropietario: boolean;
  soat: string | null;
  rtm: string | null;
  hoy: string;
  pendientes: number;
  valorPendiente: number;
  enCobroCoactivo: number;
  impuestoMora: number;
  impuestoCobro: number;
  siniestros12: number;
  siniestrosGraves12: number;
  /** Si la empresa usa contratos: solo entonces falta de contrato es una alerta. */
  usaContratos: boolean;
  contratoVigente: boolean;
};

const dias = (desde: string, hasta: string) => Math.round((Date.parse(`${hasta}T12:00:00Z`) - Date.parse(`${desde}T12:00:00Z`)) / 86_400_000);
const plural = (n: number, uno: string, varios: string) => `${n} ${n === 1 ? uno : varios}`;

/**
 * Qué riesgo tiene hoy un vehículo para la empresa y por qué. Alto: algo que ya genera multa, pérdida o
 * responsabilidad (documento vencido, cobro coactivo, siniestro grave, vehículo que ya no figura a su nombre sin
 * conciliar). Medio: algo que hay que atender pronto. Bajo: nada pendiente.
 */
export function riesgoDelActivo(d: DatosRiesgo): { nivel: Nivel; motivos: Motivo[] } {
  const motivos: Motivo[] = [];
  const fuera = FUERA_DEL_INVENTARIO.includes(d.estado);
  if (fuera) {
    if (d.pendientes > 0) motivos.push({ clave: "fuera_con_pendientes", nivel: "medio", texto: `Salió del inventario y tiene ${plural(d.pendientes, "comparendo pendiente", "comparendos pendientes")}` });
  } else {
    if (d.otroPropietario && d.estado === "activo") motivos.push({ clave: "sin_conciliar", nivel: "alto", texto: "Ya no figura a nombre de la empresa en el registro de tránsito y no se ha conciliado" });
    if (d.estado === "por_aclarar") motivos.push({ clave: "por_aclarar", nivel: "medio", texto: "Su situación en el inventario está por aclarar" });
    for (const [nombre, fecha, vencido, porVencer] of [["El seguro obligatorio", d.soat, "soat_vencido", "soat_por_vencer"], ["La revisión técnico-mecánica", d.rtm, "rtm_vencida", "rtm_por_vencer"]] as const) {
      if (!fecha) continue;
      const faltan = dias(d.hoy, fecha);
      if (faltan < 0) motivos.push({ clave: vencido, nivel: "alto", texto: `${nombre} venció hace ${plural(-faltan, "día", "días")}` });
      else if (faltan <= AVISO_DIAS) motivos.push({ clave: porVencer, nivel: "medio", texto: faltan === 0 ? `${nombre} vence hoy` : `${nombre} vence en ${plural(faltan, "día", "días")}` });
    }
    if (d.usaContratos && !d.contratoVigente) motivos.push({ clave: "sin_contrato", nivel: "medio", texto: "No tiene contrato vigente cargado: no se sabe a quién cobrarle lo que genere" });
  }
  if (d.enCobroCoactivo > 0) motivos.push({ clave: "cobro_coactivo", nivel: "alto", texto: `${plural(d.enCobroCoactivo, "comparendo en cobro coactivo", "comparendos en cobro coactivo")}` });
  if (d.impuestoCobro > 0) motivos.push({ clave: "impuesto_cobro", nivel: "alto", texto: `Impuesto vehicular en cobro coactivo (${plural(d.impuestoCobro, "vigencia", "vigencias")})` });
  if (d.siniestrosGraves12 > 0) motivos.push({ clave: "siniestro_grave", nivel: "alto", texto: `${plural(d.siniestrosGraves12, "siniestro grave", "siniestros graves")} en los últimos 12 meses` });
  const pendientesSinCobro = d.pendientes - d.enCobroCoactivo;
  if (pendientesSinCobro > 0 && !fuera) motivos.push({ clave: "pendientes", nivel: "medio", texto: `${plural(pendientesSinCobro, "comparendo pendiente", "comparendos pendientes")}` });
  if (d.impuestoMora > 0) motivos.push({ clave: "impuesto_mora", nivel: "medio", texto: `Impuesto vehicular en mora (${plural(d.impuestoMora, "vigencia", "vigencias")})` });
  const leves = d.siniestros12 - d.siniestrosGraves12;
  if (leves > 0) motivos.push({ clave: "siniestros", nivel: "medio", texto: `${plural(leves, "siniestro", "siniestros")} en los últimos 12 meses` });
  const nivel: Nivel = motivos.some(item => item.nivel === "alto") ? "alto" : motivos.length ? "medio" : "bajo";
  // Lo alto primero.
  return { nivel, motivos: [...motivos.filter(item => item.nivel === "alto"), ...motivos.filter(item => item.nivel === "medio")] };
}
export const NIVEL_TEXTO: Record<Nivel, string> = { alto: "Riesgo alto", medio: "Riesgo medio", bajo: "Sin alertas" };

// Lectura de archivos

/** VIN o número de chasis de 17 caracteres (sin I, O ni Q). */
export const VIN = /^[A-HJ-NPR-Z0-9]{17}$/;
/** Un entero de kilometraje: «45.300», «45300 km», «45,300». */
export function kilometrajeDeCelda(raw: string): number | null {
  const texto = raw.trim().replace(/\s*(KM|KMS|KILOMETROS?)\.?$/i, "");
  if (!/^\d{1,3}([.,\s]?\d{3})*$|^\d+$/.test(texto)) return null;
  const n = Number(texto.replace(/[.,\s]/g, ""));
  return Number.isInteger(n) && n >= 0 && n <= 5_000_000 ? n : null;
}
const texto = (raw: string, max: number) => { const t = raw.trim().replace(/\s+/g, " "); return t ? t.slice(0, max) : null; };

type Cabecera = { fila: number; columnas: string[] };
function cabeceraDe(tabla: string[][]): Cabecera | null {
  const fila = tabla.slice(0, 15).findIndex(row => row.some(cell => TITULO_PLACA.test(limpia(cell))));
  return fila < 0 ? null : { fila, columnas: tabla[fila].map(limpia) };
}
const indice = (cab: Cabecera, patron: RegExp, excluye: RegExp = /^$/) => cab.columnas.findIndex(text => patron.test(text) && !excluye.test(text));
const placaDe = (raw: string) => { const placa = limpia(raw).replace(/[\s-]/g, ""); return PLACA.test(placa) ? placa : null; };

export type FilaActivo = { placa: string; marca: string | null; linea: string | null; vin: string | null; entregado: string | null; valor: number | null; kilometraje: number | null };
/** Datos del activo por placa: marca, línea, VIN o chasis, fecha de entrega, valor y kilometraje. */
export function activosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaActivo>();
  let incompletas = 0, vinInvalidos = 0;
  const titulos = { marca: -1, linea: -1, vin: -1, entregado: -1, valor: -1, kilometraje: -1 };
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    titulos.marca = indice(cab, /^MARCA/);
    titulos.linea = indice(cab, /^(LINEA|REFERENCIA|MODELO COMERCIAL)/);
    titulos.vin = indice(cab, /\bVIN\b|CHASIS|SERIE|BASTIDOR/, /MOTOR/);
    titulos.entregado = indice(cab, /ENTREGA|INICIO|ACTIVACION|DESEMBOLSO/, /SOAT|TECNO|RTM|LICENCIA/);
    titulos.valor = indice(cab, /VALOR|COSTO|PRECIO/, /CUOTA|CANON|IMPUESTO|MULTA|SOAT/);
    titulos.kilometraje = indice(cab, /KILOMETR|ODOMETR|\bKM\b/);
    for (const row of tabla.slice(cab.fila + 1)) {
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      if (!placa) { if (row.some(cell => cell.trim())) incompletas += 1; continue; }
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const vinCrudo = limpia(celda(titulos.vin)).replace(/[\s-]/g, "");
      const vin = VIN.test(vinCrudo) ? vinCrudo : null;
      if (vinCrudo && !vin) vinInvalidos += 1;
      const fila: FilaActivo = {
        placa, marca: texto(celda(titulos.marca), 40), linea: texto(celda(titulos.linea), 60), vin,
        entregado: fechaDeCelda(celda(titulos.entregado)), valor: valorDeCelda(celda(titulos.valor)), kilometraje: kilometrajeDeCelda(celda(titulos.kilometraje)),
      };
      if (!fila.marca && !fila.linea && !fila.vin && !fila.entregado && fila.valor === null && fila.kilometraje === null) { incompletas += 1; continue; }
      filas.set(placa, fila);
    }
  }
  const titulo = (i: number) => (cab && i >= 0 ? tabla[cab.fila][i].trim() : null);
  return {
    filas: [...filas.values()], incompletas, vinInvalidos, conTitulos: Boolean(cab),
    columnas: { marca: titulo(titulos.marca), linea: titulo(titulos.linea), vin: titulo(titulos.vin), entregado: titulo(titulos.entregado), valor: titulo(titulos.valor), kilometraje: titulo(titulos.kilometraje) },
  };
}

export type FilaMantenimiento = { placa: string; fecha: string; tipo: (typeof TIPOS_MANTENIMIENTO)[number]; kilometraje: number | null; descripcion: string | null; taller: string | null; costo: number | null };
/** «Preventivo», «Mantenimiento programado», «Correctivo», «Reparación». */
export function tipoMantenimientoDe(raw: string): FilaMantenimiento["tipo"] | null {
  const t = limpia(raw);
  if (/PREVENT|PROGRAMAD|RUTINA|REVISION DE \d|CAMBIO DE ACEITE|SINCRONIZ/.test(t)) return "preventivo";
  if (/CORRECT|REPARA|DANO|AVERIA|FALLA|SINIESTRO|COLISION/.test(t)) return "correctivo";
  return null;
}
/** Mantenimientos por placa y fecha. El tipo sale de su columna o, si no la hay, de la descripción del trabajo. */
export function mantenimientosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaMantenimiento>();
  let incompletas = 0, sinTipo = 0;
  const t = { fecha: -1, tipo: -1, kilometraje: -1, descripcion: -1, taller: -1, costo: -1 };
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    t.fecha = indice(cab, /FECHA/, /SOAT|TECNO|RTM|PROXIM|SIGUIENTE/);
    t.tipo = indice(cab, /^TIPO|CLASE DE MANT|CLASIFICACION/);
    t.kilometraje = indice(cab, /KILOMETR|ODOMETR|\bKM\b/, /PROXIM|SIGUIENTE/);
    t.descripcion = indice(cab, /DESCRIPCION|TRABAJO|SERVICIO|ACTIVIDAD|DETALLE|OBSERVACION/);
    t.taller = indice(cab, /TALLER|PROVEEDOR|CONCESIONARIO/);
    t.costo = indice(cab, /COSTO|VALOR|TOTAL/);
    for (const row of tabla.slice(cab.fila + 1)) {
      if (!row.some(cell => cell.trim())) continue;
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      const fecha = fechaDeCelda(celda(t.fecha));
      if (!placa || !fecha) { incompletas += 1; continue; }
      const descripcion = texto(celda(t.descripcion), 300);
      const tipo = tipoMantenimientoDe(celda(t.tipo)) ?? tipoMantenimientoDe(descripcion ?? "");
      if (!tipo) { sinTipo += 1; continue; }
      const fila: FilaMantenimiento = { placa, fecha, tipo, kilometraje: kilometrajeDeCelda(celda(t.kilometraje)), descripcion, taller: texto(celda(t.taller), 80), costo: valorDeCelda(celda(t.costo)) };
      filas.set(`${placa}|${fecha}|${tipo}|${descripcion ?? ""}`, fila);
    }
  }
  const titulo = (i: number) => (cab && i >= 0 ? tabla[cab.fila][i].trim() : null);
  return { filas: [...filas.values()], incompletas, sinTipo, conTitulos: Boolean(cab), columnas: { fecha: titulo(t.fecha), tipo: titulo(t.tipo), kilometraje: titulo(t.kilometraje), costo: titulo(t.costo) } };
}

export type FilaSiniestro = { placa: string; ocurrido: string; tipo: TipoSiniestro; heridos: number; fallecidos: number; municipio: string | null; costoDirecto: number | null; indemnizado: number | null; reclamo: (typeof RECLAMOS)[number] };
/** El nivel del siniestro a partir de su descripción o de cuántos heridos y fallecidos dejó. */
export function tipoSiniestroDe(raw: string, heridos: number, fallecidos: number): TipoSiniestro | null {
  const t = limpia(raw);
  if (fallecidos > 0 || /MUERT|FALLEC|FATAL|HOMICIDIO/.test(t)) return "fatalidad";
  if (/HURTO|ROBO|SUSTRAC/.test(t)) return "hurto";
  if (/GRAVE/.test(t)) return "heridos_graves";
  if (heridos > 0 || /HERID|LESION|LESIONAD/.test(t)) return "heridos_leves";
  if (/DANO|DANOS|CHOQUE|COLISION|VOLCAMIENTO|ATROPELL|CAIDA|PERDIDA PARCIAL|PERDIDA TOTAL/.test(t)) return "solo_danos";
  return null;
}
const enteroDe = (raw: string) => { const n = Number(raw.trim().replace(/\.0+$/, "")); return Number.isInteger(n) && n >= 0 && n <= 500 ? n : 0; };
function reclamoDe(raw: string): FilaSiniestro["reclamo"] {
  const t = limpia(raw);
  if (/NEGAD|OBJETAD|RECHAZ|DESIST/.test(t)) return "negado";
  if (/PAGAD|INDEMNIZAD|CERRAD|LIQUIDAD/.test(t)) return "pagado";
  if (/TRAMITE|ABIERT|RECLAM|PENDIENTE|EN ESTUDIO|AVISAD/.test(t)) return "en_tramite";
  return "sin_reclamo";
}
/**
 * Siniestros por placa y fecha, como los entrega una aseguradora. Nunca se leen columnas de personas: aunque el archivo
 * traiga nombres o documentos de conductores o lesionados, solo se toman los números.
 */
export function siniestrosDeTabla(tabla: string[][]) {
  const cab = cabeceraDe(tabla);
  const filas = new Map<string, FilaSiniestro>();
  let incompletas = 0, sinTipo = 0;
  if (cab) {
    const cPlaca = indice(cab, /PLACA/);
    const cFecha = indice(cab, /FECHA/, /AVISO|PAGO|RECLAM|RADICA|CIERRE/);
    const cTipo = indice(cab, /TIPO|CLASE|GRAVEDAD|COBERTURA|AMPARO|CAUSA|DESCRIPCION/);
    const cHeridos = indice(cab, /HERID|LESIONAD/);
    const cFallecidos = indice(cab, /FALLECID|MUERT|VICTIMAS? FATAL/);
    const cMunicipio = indice(cab, /MUNICIPIO|CIUDAD|LUGAR/);
    const cCosto = indice(cab, /COSTO|VALOR (DEL )?(SINIESTRO|DANO|RECLAM)|PERDIDA|ESTIMAD/, /PAGAD|INDEMNIZ/);
    const cIndemnizado = indice(cab, /PAGAD|INDEMNIZ/);
    const cReclamo = indice(cab, /ESTADO/);
    for (const row of tabla.slice(cab.fila + 1)) {
      if (!row.some(cell => cell.trim())) continue;
      const celda = (i: number) => (i >= 0 ? row[i] ?? "" : "");
      const placa = cPlaca >= 0 ? placaDe(row[cPlaca] ?? "") : null;
      const ocurrido = fechaDeCelda(celda(cFecha));
      if (!placa || !ocurrido) { incompletas += 1; continue; }
      const heridos = enteroDe(celda(cHeridos)), fallecidos = enteroDe(celda(cFallecidos));
      const tipo = tipoSiniestroDe(celda(cTipo), heridos, fallecidos);
      if (!tipo) { sinTipo += 1; continue; }
      filas.set(`${placa}|${ocurrido}|${tipo}`, { placa, ocurrido, tipo, heridos, fallecidos, municipio: texto(celda(cMunicipio), 80), costoDirecto: valorDeCelda(celda(cCosto)), indemnizado: valorDeCelda(celda(cIndemnizado)), reclamo: reclamoDe(celda(cReclamo)) });
    }
  }
  return { filas: [...filas.values()], incompletas, sinTipo, conTitulos: Boolean(cab) };
}

export type EstadoDocumento = "vigente" | "por_vencer" | "vencido" | "sin_dato";
export const ESTADO_DOCUMENTO_TEXTO: Record<EstadoDocumento, string> = { vigente: "Vigente", por_vencer: "Por vencer", vencido: "Vencido", sin_dato: "Sin dato" };
/** Situación de un documento con vencimiento (seguro obligatorio, revisión) en un día dado. */
export function estadoDocumento(vence: string | null, hoy: string): EstadoDocumento {
  if (!vence) return "sin_dato";
  const faltan = dias(hoy, vence);
  return faltan < 0 ? "vencido" : faltan <= AVISO_DIAS ? "por_vencer" : "vigente";
}

/** Grupos de motivos que un indicador cuenta juntos; filtran la lista igual que un motivo. */
export const GRUPOS_MOTIVO = {
  documentos_vencidos: { texto: "Seguro obligatorio o revisión vencidos", claves: ["soat_vencido", "rtm_vencida"] as ClaveMotivo[] },
  con_pendientes: { texto: "Comparendos pendientes, en cobro coactivo o no", claves: ["pendientes", "cobro_coactivo"] as ClaveMotivo[] },
} as const;
export type GrupoMotivo = keyof typeof GRUPOS_MOTIVO;
export type FiltroMotivo = ClaveMotivo | GrupoMotivo;
export const FILTROS_MOTIVO = [...CLAVES_MOTIVO, ...(Object.keys(GRUPOS_MOTIVO) as GrupoMotivo[])] as FiltroMotivo[];
export const clavesDelFiltro = (filtro: FiltroMotivo): readonly ClaveMotivo[] => (filtro in GRUPOS_MOTIVO ? GRUPOS_MOTIVO[filtro as GrupoMotivo].claves : [filtro as ClaveMotivo]);
export const textoDelFiltro = (filtro: FiltroMotivo) => (filtro in GRUPOS_MOTIVO ? GRUPOS_MOTIVO[filtro as GrupoMotivo].texto : MOTIVOS[filtro as ClaveMotivo]);
