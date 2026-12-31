/**
 * Conector del impuesto vehicular en EDESK PRISMA (operador SYC): Santander y Caquetá. Consulta pública solo por
 * placa, sin captcha. La página abre una sesión de visitante que arma ella misma al cargar, así que la consulta se
 * hace con un navegador sin pantalla que recorre la página pública como cualquier visitante (no se reproduce a mano
 * ese ingreso). Flujo verificado el 19/11/2026 con PUS342 (Santander) y PSZ013 (Caquetá):
 *  1. Portada del departamento, tarjeta «Impuesto de Vehículos».
 *  2. Campo «Buscar por placa o documento» con la placa: la página llama ValidationPublicMenu.aspx. Si el vehículo
 *     está inscrito, la respuesta trae la acción IUVA.EviewDetailVehicles; si no, un aviso de placa no inscrita.
 *  3. La página llama EviewDetailVehicles.aspx: la lista `crearListECO` trae una fila por vigencia con el año, el
 *     estado («Pagado», «Con deuda») y el valor («$1.689.688»).
 * El portal no da en esta vista la fecha de pago, el avalúo ni el formulario.
 */
import type { VigenciaPortal } from "@shared/impuestos";
import type { DatosVehiculo } from "./antioquia";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";

const BASE = "https://edeskprisma.syc.com.co";
export const DEPARTAMENTOS_PRISMA = {
  SANTANDER: "SANTANDER",
  CAQUETA: "CAQUETA",
  HUILA: "HUILA",
  PUTUMAYO: "PUTUMAYO",
  ARAUCA: "ARAUCA",
  "LA GUAJIRA": "GUAJIRA",
} as const;
type Departamento = keyof typeof DEPARTAMENTOS_PRISMA;

const ENTIDAD_PRISMA: Record<Departamento, string> = {
  SANTANDER: "Gobernación de Santander — Secretaría de Hacienda Departamental",
  CAQUETA: "Gobernación de Caquetá — Secretaría de Hacienda Departamental",
  HUILA: "Gobernación del Huila — Secretaría de Hacienda Departamental",
  PUTUMAYO: "Gobernación del Putumayo — Secretaría de Hacienda Departamental",
  ARAUCA: "Gobernación de Arauca — Secretaría de Hacienda Departamental",
  "LA GUAJIRA": "Gobernación de La Guajira — Secretaría de Hacienda Departamental",
};

const limpio = (html: string) => html.replace(/<[^>]+>/g, " ").replace(/&nbsp;/g, " ").replace(/\b(chevron_right|check|close)\b/g, " ").replace(/\s+/g, " ").trim();

function estadoDe(texto: string): VigenciaPortal["estado"] | null {
  const t = texto.normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase();
  if (/COACTIV|EMBARG|JURIDIC|PROCESO/.test(t)) return "en_cobro";
  if (/CON DEUDA|MORA|PENDIENTE|POR PAGAR/.test(t)) return "en_mora";
  if (/PAGAD|AL DIA/.test(t)) return "al_dia";
  return null;
}

/**
 * Vigencias a partir del texto de cada fila de la lista («2026 Con deuda $5.772.000»). Una fila con un estado que no
 * se reconoce detiene la lectura: mejor un error que marcar «al día» algo que no se entendió.
 */
export function leerVigenciasPrisma(filas: string[]): VigenciaPortal[] {
  const vigencias = new Map<number, VigenciaPortal>();
  for (const fila of filas) {
    const texto = limpio(fila);
    const m = /^((?:19|20)\d{2})\s+(.+?)\s+\$\s?([\d.]+)(?:,\d{1,2})?\b/.exec(texto);
    if (!m) throw new Error(`fila de vigencia sin la forma esperada: «${texto.slice(0, 60)}»`);
    const estado = estadoDe(m[2]);
    if (!estado) throw new Error(`estado de vigencia no reconocido: «${m[2].slice(0, 40)}»`);
    const monto = Number(m[3].replace(/\./g, ""));
    const vigencia = Number(m[1]);
    vigencias.set(vigencia, estado === "al_dia"
      ? { vigencia, valor: 0, estado, vence: null, fechaPago: null, valorPagado: monto || null, avaluo: null, formulario: null, proceso: null }
      : { vigencia, valor: monto, estado, vence: null, fechaPago: null, valorPagado: null, avaluo: null, formulario: null, proceso: estado === "en_cobro" ? "Cobro coactivo" : null });
  }
  return [...vigencias.values()].sort((a, b) => b.vigencia - a.vigencia);
}

type Accion = { FunctionName?: string; Parameter?: { FunctionName?: string; items?: { text?: unknown }[] } };
type Respuesta = { ErrorCode?: string; ErrorMessage?: string; JavaScriptActions?: Accion[] };

/** El aviso del portal cuando la placa no está inscrita en ese departamento (llega en la búsqueda o en el detalle). */
const noInscrita = (respuesta: Respuesta) => respuesta.ErrorCode !== "0" && /no se encuentra inscrita/i.test(respuesta.ErrorMessage ?? "");

/** Si la respuesta de la búsqueda lleva al detalle del vehículo. `null` = la placa no está inscrita en el portal. */
export function buscoVehiculo(respuesta: Respuesta): boolean | null {
  if ((respuesta.JavaScriptActions ?? []).some(a => a.Parameter?.FunctionName === "IUVA.EviewDetailVehicles")) return true;
  return noInscrita(respuesta) ? null : false;
}

/** Textos de las filas de vigencias en la respuesta del detalle. `[]` = la placa no está inscrita; `null` = respuesta inesperada. */
export function filasDelDetalle(respuesta: Respuesta): string[] | null {
  if (noInscrita(respuesta)) return [];
  const lista = (respuesta.JavaScriptActions ?? []).find(a => a.FunctionName === "crearListECO")?.Parameter;
  return lista?.items ? lista.items.map(item => String(item.text ?? "")) : null;
}

/** Consulta una placa. `vigencias` vacío = el portal no tiene el vehículo inscrito. */
export async function consultarPrisma(departamento: Departamento, placa: string, documento?: string, datos?: DatosVehiculo): Promise<{ vigencias: VigenciaPortal[]; certificadoPdf?: Buffer }> {
  const { chromium } = await import("playwright-core");
  const browser = await chromium.launch({ headless: true, executablePath: process.env.SEDE_CHROMIUM || undefined, args: ["--disable-dev-shm-usage"] });
  try {
    const page = await (await browser.newContext({ locale: "es-CO", viewport: { width: 1280, height: 900 } })).newPage();
    await page.goto(`${BASE}/${DEPARTAMENTOS_PRISMA[departamento]}`, { timeout: 60_000 });
    await page.getByText("Impuesto de Vehículos", { exact: true }).first().click({ timeout: 40_000 });
    const campo = page.getByPlaceholder("Buscar por placa o documento");
    await campo.waitFor({ state: "visible", timeout: 40_000 });
    // El calendario de pago se abre encima de la búsqueda: se cierra como lo haría un visitante.
    await page.waitForTimeout(1500);
    await page.getByRole("button", { name: "Cerrar", exact: true }).first().click({ timeout: 5_000 }).catch(() => undefined);
    const menu = page.waitForResponse(r => r.url().includes("/ValidationPublicMenu.aspx"), { timeout: 60_000 });
    const detalle = page.waitForResponse(r => r.url().includes("/EviewDetailVehicles.aspx"), { timeout: 60_000 });
    detalle.catch(() => undefined);
    await campo.fill(placa);
    await campo.press("Enter");
    const encontrado = buscoVehiculo((await (await menu).json()) as Respuesta);
    if (encontrado === null) return { vigencias: [] };
    if (!encontrado) throw new Error(`${departamento}: la búsqueda no llevó al detalle del vehículo`);
    const filas = filasDelDetalle((await (await detalle).json()) as Respuesta);
    if (!filas) throw new Error(`${departamento}: el detalle no trae la lista de vigencias`);
    const vigencias = leerVigenciasPrisma(filas);
    let certificadoPdf: Buffer | undefined;
    if (vigencias.length > 0 && vigencias.every(v => v.estado === "al_dia")) {
      await page.waitForTimeout(800);
      const impreso = await page.pdf({ format: "Letter", printBackground: true }).catch(() => null);
      if (impreso && impreso.subarray(0, 5).toString() === "%PDF-") certificadoPdf = Buffer.from(impreso);
      if (!certificadoPdf) {
        certificadoPdf = await pdfEstadoCuentaDepartamento({
          departamento,
          entidad: ENTIDAD_PRISMA[departamento],
          portalUrl: `${BASE}/${DEPARTAMENTOS_PRISMA[departamento]}`,
          placa,
          propietario: datos?.propietario,
          documento,
          modelo: datos?.modelo,
          organismo: datos?.organismo,
          colorPrimario: "#1b4f72",
          vigencias,
        }).catch(() => undefined);
      }
    }
    return { vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
  } finally {
    await browser.close().catch(() => undefined);
  }
}

export const consultarSantander = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("SANTANDER", placa, documento, datos);
export const consultarCaqueta = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("CAQUETA", placa, documento, datos);
export const consultarHuilaPrisma = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("HUILA", placa, documento, datos);
export const consultarPutumayo = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("PUTUMAYO", placa, documento, datos);
export const consultarArauca = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("ARAUCA", placa, documento, datos);
export const consultarLaGuajira = (placa: string, documento?: string, datos?: DatosVehiculo) => consultarPrisma("LA GUAJIRA", placa, documento, datos);
