/**
 * Conector del impuesto vehicular de Cundinamarca (Secretaría de Hacienda, sistema SIVER). El portal solo responde a
 * IPs colombianas: la consulta sale por el proxy de la casa con salida en Colombia (`IMPUESTO_PROXY`, ver
 * datos/impuestos y la memoria cea-tunel-salida-colombia). No hay captcha. Consulta por placa y NIT de la empresa.
 *
 * Flujo verificado el 2026-11-13 con placas reales de la flota:
 *  1. GET primeraa.php (redirige) da la cookie de sesión.
 *  2. POST validarVehiculo.php {placa, contribuyente} → {"status":1,"message":"<clase>"} si el vehículo está registrado
 *     a ese documento (clase 1 vehículos, 2 motos, 3 carga); status 2 = no registrado en Cundinamarca.
 *  3. GET <clase>/listado.php?placa&contribuyente → HTML con las vigencias en tres secciones: con proceso fiscal o
 *     coactivo (en cobro), sin proceso y con deuda (en mora), sin parametrización y con deuda (en mora, sin valor), y
 *     una fila TOTALES. Sin filas de vigencia y con TOTALES en cero, el vehículo está al día.
 *  4. POST redirect/segunda.php {placa} → histórico de pagos: por vigencia, formulario, fecha y valor del pago, avalúo y
 *     estado del proceso fiscal (verificado: KFZ871 trae sus seis vigencias pagadas 2021-2026).
 * Solo se guarda lo que la respuesta afirma; una página que no tenga la tabla esperada no se guarda.
 */
import { ProxyAgent, fetch as undiciFetch } from "undici";
import type { VigenciaPortal } from "@shared/impuestos";
import type { DatosVehiculo } from "./antioquia";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";

/** Portales del mismo sistema: mismas páginas bajo otra raíz. Cauca y Guaviare responden directos; los demás solo desde Colombia. */
const RAIZ = {
  Cundinamarca: "https://impuvehiculo.cundinamarca.gov.co/sivervcundinamarca",
  Cesar: "https://sivervcesar.aplicativosenlinea.com/siver-v-cesar",
  "Boyacá": "https://vehiculos.boyaca.gov.co/siver-v-boyaca",
  // Tolima: versión de SIVER sin validarVehiculo.php; el formulario se envía a primeraa.php y redirige por script al
  // listado. Verificado el 19/11/2026 con GWP353, FQO974 (al día) y KRP339, NYZ610 (2026 con mora y sanción).
  Tolima: "https://aplicativosenlinea.net/sivervtolima",
  // Cauca: SIVER directo (softwareenlanube.net), mismo flujo por primeraa.php con campo `contribuyente` y `redirect/segunda.php`.
  Cauca: "https://www.softwareenlanube.net/sivervcauca",
  // Guaviare: SIVER directo con validarVehiculo.php y redirect/segunda.php (verificado 01/12/2026).
  Guaviare: "https://sivervguaviare.aplicativosenlinea.com/siver-v-guaviare",
} as const;
type Portal = keyof typeof RAIZ;
const DIRECTO = new Set<Portal>(["Cauca", "Guaviare"]);
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
const CARPETA: Record<string, string> = { "1": "vehiculos", "2": "motos", "3": "carga" };

export type VigenciaConsultada = VigenciaPortal;
export type ResultadoPortal = { nombre: string | null; vigencias: VigenciaConsultada[]; certificadoPdf?: Buffer };

const ENTIDAD_SIVER: Record<Portal, string> = {
  Cundinamarca: "Gobernación de Cundinamarca — Secretaría de Hacienda — Dirección de Rentas",
  Cesar: "Gobernación del Cesar — Secretaría de Hacienda Departamental",
  "Boyacá": "Gobernación de Boyacá — Secretaría de Hacienda — Dirección de Recaudo y Fiscalización",
  Tolima: "Gobernación del Tolima — Secretaría de Hacienda — Dirección de Rentas e Ingresos",
  Cauca: "Gobernación del Cauca — Secretaría de Hacienda Departamental",
  Guaviare: "Gobernación del Guaviare — Secretaría de Hacienda Departamental",
};

function fichaHistoricoSiver(html: string): { modelo: string | null; fechaIngreso: string | null; motivoIngreso: string | null } {
  const campo = (etiqueta: string) => new RegExp(`${etiqueta}\\s*:\\s*<\\/td>\\s*<td[^>]*>([\\s\\S]*?)<\\/td>`, "i")
    .exec(html)?.[1]?.replace(/<[^>]+>/g, " ").replace(/&nbsp;/g, " ").replace(/\s+/g, " ").trim() || null;
  return {
    modelo: campo("Modelo"),
    fechaIngreso: campo("Fecha Ingreso"),
    motivoIngreso: campo("Motivo Ingreso"),
  };
}

export const proxyColombiaConfigurado = () => Boolean(process.env.IMPUESTO_PROXY);

let agente: ProxyAgent | null = null;
export function dispatcher(): ProxyAgent {
  const proxy = process.env.IMPUESTO_PROXY;
  if (!proxy) throw new Error("IMPUESTO_PROXY no configurado: los portales que solo responden en Colombia no se pueden consultar");
  agente ??= new ProxyAgent(proxy);
  return agente;
}

/** Peticiones con cookies propias y redirecciones manuales (las cookies de una redirección se perderían si no). */
class Sesion {
  private cookies = new Map<string, string>();
  constructor(private readonly directo = false) {}
  private guardar(headers: Headers) {
    for (const c of headers.getSetCookie?.() ?? []) {
      const [par] = c.split("; ");
      const [claveValor] = par.split(";");
      const i = claveValor.indexOf("=");
      if (i > 0) this.cookies.set(claveValor.slice(0, i).trim(), claveValor.slice(i + 1).trim());
    }
  }
  private cabecera() { return [...this.cookies].map(([k, v]) => `${k}=${v}`).join("; "); }
  async pedir(url: string, init: { method?: string; body?: string; ajax?: boolean } = {}): Promise<{ status: number; texto: string }> {
    let actual = url;
    for (let saltos = 0; saltos < 5; saltos += 1) {
      const res = await undiciFetch(actual, {
        method: init.method ?? "GET",
        body: init.body,
        redirect: "manual",
        ...(this.directo ? {} : { dispatcher: dispatcher() }),
        signal: AbortSignal.timeout(30_000),
        headers: {
          "user-agent": UA,
          cookie: this.cabecera(),
          ...(init.body ? { "content-type": "application/x-www-form-urlencoded" } : {}),
          ...(init.ajax ? { "x-requested-with": "XMLHttpRequest" } : {}),
        },
      });
      this.guardar(res.headers as unknown as Headers);
      const destino = res.headers.get("location");
      if (res.status >= 300 && res.status < 400 && destino) {
        actual = new URL(destino, actual).toString();
        init = {};
        await res.arrayBuffer();
        continue;
      }
      // El portal entrega Latin-1.
      const texto = new TextDecoder("latin1").decode(await res.arrayBuffer());
      return { status: res.status, texto };
    }
    throw new Error("Cundinamarca redirigió demasiadas veces");
  }
}

const entidades = (s: string) => s
  .replace(/&nbsp;/g, " ").replace(/&amp;/g, "&").replace(/&#(\d+);/g, (_, n) => String.fromCharCode(Number(n)))
  .replace(/&([a-z])(acute|tilde);/gi, (_, l) => l);
const celdasDe = (fila: string) => [...fila.matchAll(/<t[dh][^>]*>([\s\S]*?)<\/t[dh]>/gi)].map(m => entidades(m[1].replace(/<[^>]+>/g, "")).replace(/\s+/g, " ").trim());
const sinTildes = (s: string) => s.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase();

/** Valor en pesos de una celda: «1.234.567», «$ 1.234.567», «1,234,567» o «1.234.567,00». */
export function pesos(celda: string | undefined): number | null {
  if (!celda) return null;
  let t = celda.replace(/[^\d.,-]/g, "");
  if (!/\d/.test(t)) return null;
  if (/,\d{1,2}$/.test(t)) t = t.replace(/\./g, "").replace(",", ".");
  else if (/\.\d{1,2}$/.test(t) && /,/.test(t)) t = t.replace(/,/g, "");
  else t = t.replace(/[.,]/g, "");
  const n = Number(t);
  return Number.isFinite(n) && n >= 0 && n < 1e11 ? n : null;
}

/**
 * Lee el listado de liquidación. Devuelve `null` si la página no tiene la tabla esperada (no se guarda nada).
 * Las columnas se ubican por su título; cada fila de vigencia se alinea por la celda del año.
 */
export function leerListado(html: string, anioActual: number): VigenciaConsultada[] | null {
  const filas = [...html.matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/gi)].map(m => celdasDe(m[1]));
  const iTitulos = filas.findIndex(c => c.some(x => sinTildes(x) === "VIGENCIA") && c.some(x => sinTildes(x).includes("TOTAL PAGAR")));
  const tieneTotales = filas.some(c => c.some(x => sinTildes(x) === "TOTALES"));
  if (iTitulos < 0 || !tieneTotales) return null;
  const titulos = filas[iTitulos].map(sinTildes);
  const colVigencia = titulos.indexOf("VIGENCIA");
  const colTotal = titulos.findIndex(x => x.includes("TOTAL PAGAR"));
  const vigencias: VigenciaConsultada[] = [];
  let seccion: VigenciaPortal["estado"] | "sin_valor" | null = null;
  for (const c of filas.slice(iTitulos + 1)) {
    const texto = sinTildes(c.join(" "));
    if (/PROCESO FISCAL O COACTIVO/.test(texto)) { seccion = "en_cobro"; continue; }
    if (/SIN PARAMETRIZACION/.test(texto)) { seccion = "sin_valor"; continue; }
    if (/SIN PROCESO Y CON DEUDA/.test(texto)) { seccion = "en_mora"; continue; }
    const iAnio = c.findIndex(x => /^\d{4}$/.test(x) && Number(x) >= 1990 && Number(x) <= anioActual + 1);
    if (iAnio < 0 || seccion === null) continue;
    const vigencia = Number(c[iAnio]);
    const total = seccion === "sin_valor" ? null : pesos(c[iAnio - colVigencia + colTotal]);
    vigencias.push({ vigencia, valor: total, estado: seccion === "sin_valor" ? "en_mora" : seccion, vence: null });
  }
  // Sin vigencias con deuda: al día. Se registra la vigencia en curso en cero para que conste la consulta.
  if (vigencias.length === 0) return [{ vigencia: anioActual, valor: 0, estado: "al_dia", vence: null }];
  return vigencias;
}

/**
 * Listado de Tolima: no separa la deuda por secciones; cada fila con año es una vigencia pendiente por su «Total
 * Pagar». Devuelve `null` si no trae la tabla esperada, o si TOTALES muestra un valor y no se pudo leer ninguna fila
 * (mejor un error que marcar «al día» una deuda que no se entendió).
 */
export function leerListadoTolima(html: string, anioActual: number): VigenciaConsultada[] | null {
  const filas = [...html.matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/gi)].map(m => celdasDe(m[1]));
  const iTitulos = filas.findIndex(c => sinTildes(c[0] ?? "") === "VIGENCIA" && c.some(x => sinTildes(x).includes("TOTAL PAGAR")));
  const totales = filas.find(c => sinTildes(c[0] ?? "") === "TOTALES");
  if (iTitulos < 0 || !totales) return null;
  const titulos = filas[iTitulos].map(sinTildes);
  const colTotal = titulos.findIndex(x => x.includes("TOTAL PAGAR")), colAvaluo = titulos.indexOf("AVALUO");
  const vigencias: VigenciaConsultada[] = [];
  for (const c of filas.slice(iTitulos + 1)) {
    if (!/^\d{4}$/.test(c[0] ?? "")) continue;
    const vigencia = Number(c[0]);
    if (vigencia < 1990 || vigencia > anioActual + 1) continue;
    vigencias.push({ vigencia, valor: pesos(c[colTotal]), estado: "en_mora", vence: null, avaluo: colAvaluo >= 0 ? pesos(c[colAvaluo]) : null });
  }
  const conValor = totales.slice(1).some(x => (pesos(x) ?? 0) > 0);
  if (vigencias.length === 0 && conValor) return null;
  if (vigencias.length === 0) return [{ vigencia: anioActual, valor: 0, estado: "al_dia", vence: null }];
  return vigencias;
}

/** Fecha del portal («2025-04-23» o «26-03-2026») a AAAA-MM-DD. */
export function fechaPortal(celda: string | undefined): string | null {
  const t = (celda ?? "").trim();
  let m = /^(\d{4})-(\d{2})-(\d{2})/.exec(t);
  if (m) return `${m[1]}-${m[2]}-${m[3]}`;
  m = /^(\d{2})[-/](\d{2})[-/](\d{4})/.exec(t);
  return m ? `${m[3]}-${m[2]}-${m[1]}` : null;
}

/** Lee el histórico de pagos. `null` si la página no trae la tabla esperada. */
export function leerHistorico(html: string): VigenciaPortal[] | null {
  const filas = [...html.matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/gi)].map(m => celdasDe(m[1]));
  const iTitulos = filas.findIndex(c => c.map(sinTildes).includes("VIGENCIA") && c.map(sinTildes).some(x => x.includes("VALOR PAGO")));
  if (iTitulos < 0) return null;
  const t = filas[iTitulos].map(sinTildes);
  const col = (nombre: string) => t.findIndex(x => x.includes(nombre));
  const cV = col("VIGENCIA"), cF = col("FORMULARIO"), cFe = t.findIndex(x => x === "FECHA"), cP = col("VALOR PAGO"), cA = col("AVALUO"), cE = col("ESTADO PROCESO");
  const salida: VigenciaPortal[] = [];
  for (const c of filas.slice(iTitulos + 1)) {
    if (!/^\d{4}$/.test(c[cV] ?? "")) continue;
    const vigencia = Number(c[cV]);
    if (vigencia < 1990) continue;
    // Una fila con el año y sin fecha ni valor de pago no es un pago (Tolima lista años vacíos): no cuenta como al día.
    if (!fechaPortal(c[cFe]) && !pesos(c[cP])) continue;
    salida.push({
      vigencia, valor: 0, estado: "al_dia", vence: null,
      fechaPago: fechaPortal(c[cFe]), valorPagado: pesos(c[cP]), avaluo: pesos(c[cA]),
      formulario: /^[0-9A-Za-z-]{4,30}$/.test(c[cF] ?? "") ? c[cF] : null,
      proceso: cE >= 0 && c[cE] ? c[cE] : null,
    });
  }
  return salida;
}

/** Une lo pagado (histórico) con lo adeudado (liquidación): una vigencia con deuda manda sobre su pago parcial. */
export function unirVigencias(pagadas: VigenciaPortal[], adeudadas: VigenciaPortal[]): VigenciaPortal[] {
  const por = new Map<number, VigenciaPortal>();
  for (const p of pagadas) por.set(p.vigencia, p);
  for (const d of adeudadas) {
    const pago = por.get(d.vigencia);
    por.set(d.vigencia, { ...d, fechaPago: pago?.fechaPago ?? null, valorPagado: pago?.valorPagado ?? null, avaluo: pago?.avaluo ?? d.avaluo ?? null, formulario: pago?.formulario ?? null, proceso: pago?.proceso ?? null });
  }
  return [...por.values()].sort((a, b) => b.vigencia - a.vigencia);
}

async function armarCertificadoSiver(portal: Portal, placa: string, nit: string, htmlHistorico: string, vigencias: VigenciaPortal[], datos?: DatosVehiculo): Promise<Buffer | undefined> {
  if (!vigencias.length || !vigencias.every(v => v.estado === "al_dia")) return undefined;
  const ficha = fichaHistoricoSiver(htmlHistorico);
  return pdfEstadoCuentaDepartamento({
    departamento: portal,
    entidad: ENTIDAD_SIVER[portal],
    portalUrl: RAIZ[portal],
    titulo: "HISTÓRICO DE PAGOS Y ESTADO DE CUENTA — IMPUESTO SOBRE VEHÍCULOS AUTOMOTORES",
    placa,
    propietario: datos?.propietario,
    documento: nit,
    modelo: ficha.modelo ?? datos?.modelo,
    organismo: datos?.organismo,
    fechaIngreso: ficha.fechaIngreso,
    motivoIngreso: ficha.motivoIngreso,
    colorPrimario: "#2BA0D2",
    vigencias,
  }).catch(() => undefined);
}

async function consultarUnaVez(portal: Portal, placa: string, nit: string, datos?: DatosVehiculo): Promise<ResultadoPortal> {
  const BASE = `${RAIZ[portal]}/liquidacionweb`, REDIRECT = `${RAIZ[portal]}/redirect`;
  const directo = DIRECTO.has(portal);
  const sesion = new Sesion(directo);
  await sesion.pedir(`${BASE}/primeraa.php`);
  const anio = Number(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric" }).format(new Date()));
  if (portal === "Tolima" || portal === "Cauca") return flujoFormularioDirecto(portal, sesion, directo, BASE, REDIRECT, placa, nit, anio, datos);
  const v = await sesion.pedir(`${BASE}/validarVehiculo.php`, { method: "POST", body: new URLSearchParams({ placa, contribuyente: nit }).toString(), ajax: true });
  let r: { status?: number | string; message?: string };
  try { r = JSON.parse(v.texto.trim()); } catch { throw new Error(`${portal} respondió algo inesperado (${v.status})`); }
  if (String(r.status) === "2") return { nombre: null, vigencias: [] };
  if (String(r.status) !== "1") throw new Error(`${portal} no confirmó el vehículo`);
  const carpeta = CARPETA[String(r.message)] ?? "vehiculos";
  const listado = await sesion.pedir(`${BASE}/${carpeta}/listado.php?${new URLSearchParams({ placa, contribuyente: nit })}`);
  const deudas = leerListado(listado.texto, anio);
  if (deudas === null) throw new Error(`La liquidación de ${portal} no trae la tabla esperada`);
  // Histórico de pagos (otra sesión). Cundinamarca solo pide la placa; los demás, también el documento.
  const historial = new Sesion(directo);
  await historial.pedir(`${REDIRECT}/primera.php`);
  const h = await historial.pedir(`${REDIRECT}/segunda.php`, { method: "POST", body: new URLSearchParams(portal === "Cundinamarca" ? { placa, agregar: "Consultar" } : { placa, contribuyente: nit, agregar: "Consultar" }).toString() });
  const pagadas = leerHistorico(h.texto) ?? [];
  // Sin deuda, la liquidación devuelve la vigencia en curso «al día» inferida: solo se usa si no hay histórico.
  const adeudadas = deudas.filter(d => d.estado !== "al_dia");
  const vigencias = pagadas.length > 0 || adeudadas.length > 0 ? unirVigencias(pagadas, adeudadas) : deudas;
  const certificadoPdf = await armarCertificadoSiver(portal, placa, nit, h.texto, vigencias, datos);
  return { nombre: null, vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
}

/** Tolima y Cauca: placa y documento al formulario primeraa.php; si corresponden, redirige al listado. Luego el histórico. */
async function flujoFormularioDirecto(portal: "Tolima" | "Cauca", sesion: Sesion, directo: boolean, BASE: string, REDIRECT: string, placa: string, nit: string, anio: number, datos?: DatosVehiculo): Promise<ResultadoPortal> {
  const campos: Record<string, string> = portal === "Cauca" ? { placa, contribuyente: nit, agregar: "Continuar" } : { placa, documento: nit, agregar: "Continuar" };
  const r = await sesion.pedir(`${BASE}/primeraa.php`, { method: "POST", body: new URLSearchParams(campos).toString() });
  if (/No corresponde a la placa/i.test(r.texto)) return { nombre: null, vigencias: [] };
  const ruta = /document\.location\.href=['"]((?:vehiculos|motos|carga)\/listado\.php\?[^'"]+)['"]/.exec(r.texto)?.[1];
  if (!ruta) throw new Error(`${portal} no confirmó el vehículo`);
  const htmlListado = (await sesion.pedir(`${BASE}/${ruta}`)).texto;
  const deudas = portal === "Tolima" ? leerListadoTolima(htmlListado, anio) : (leerListado(htmlListado, anio) ?? leerListadoTolima(htmlListado, anio));
  if (deudas === null) throw new Error(`La liquidación de ${portal} no trae la tabla esperada`);
  const historial = new Sesion(directo);
  await historial.pedir(`${REDIRECT}/primera.php`);
  const h = await historial.pedir(`${REDIRECT}/segunda.php`, { method: "POST", body: new URLSearchParams({ placa, documento: nit, agregar: "Consultar" }).toString() });
  const pagadas = leerHistorico(h.texto) ?? [];
  const adeudadas = deudas.filter(d => d.estado !== "al_dia");
  const vigencias = pagadas.length > 0 || adeudadas.length > 0 ? unirVigencias(pagadas, adeudadas) : deudas;
  const certificadoPdf = await armarCertificadoSiver(portal, placa, nit, h.texto, vigencias, datos);
  return { nombre: null, vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
}

/** Consulta una placa. Reintenta una vez: la salida en Colombia es un túnel VPN que a veces se reconecta. */
async function consultar(portal: Portal, placa: string, nit: string, datos?: DatosVehiculo): Promise<ResultadoPortal> {
  try { return await consultarUnaVez(portal, placa, nit, datos); } catch (error) {
    await new Promise(resolve => setTimeout(resolve, 5_000));
    try { return await consultarUnaVez(portal, placa, nit, datos); } catch { throw error; }
  }
}
export const consultarCundinamarca = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Cundinamarca", placa, nit, datos);
export const consultarCesar = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Cesar", placa, nit, datos);
export const consultarBoyaca = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Boyacá", placa, nit, datos);
export const consultarTolima = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Tolima", placa, nit, datos);
export const consultarCauca = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Cauca", placa, nit, datos);
export const consultarGuaviare = (placa: string, nit: string, datos?: DatosVehiculo) => consultar("Guaviare", placa, nit, datos);
