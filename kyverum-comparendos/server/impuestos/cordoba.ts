/**
 * Conector del impuesto vehicular de Córdoba (Gobernación, Secretaría de Hacienda). Consulta solo por placa, sin captcha;
 * responde solo desde Colombia (va por la salida colombiana). Flujo verificado el 2026-11-13 con IUS547:
 *  1. GET IUVA_001.jsp?Opcion=1: cookie de sesión y `csrfToken`.
 *  2. POST BuscarPlaca.do {csrfToken, txt_NumPlaca, opcionSeleccionada: 1}: ficha del vehículo con el enlace «Ver Estado
 *     de Cuenta» (`Estado_Cuenta?placa=…`). Sin ese enlace, el portal no tiene el vehículo.
 *  3. GET de ese enlace: PDF «Relación de pagos» con Vigencia | Capital | Int. Mora | Descuento | Total Pagado | Saldo Total.
 *  4. GET IUVA_DEC_001.jsp?txt_Num_Placa=…: declaraciones con Preimpreso | Vigencia | Periodo | Tipo | Banco | Fecha.
 * El portal no da el avalúo.
 */
import { fetch as undiciFetch } from "undici";
import type { VigenciaPortal } from "@shared/impuestos";
import { textoDePdf } from "./bogota";
import { dispatcher, fechaPortal } from "./cundinamarca";

/** Portales del mismo proveedor: mismas páginas bajo otra dirección. */
const BASES = { "Córdoba": "https://impuestos.cordoba.gov.co/VehiculosCor", Huila: "https://vehiculos.huila.gov.co/HUIVehiculos" } as const;
type Portal = keyof typeof BASES;
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
const pesos = (s: string) => Number(s.replace(/\./g, ""));

/** Filas de la relación de pagos (texto del PDF). `null` si no trae la tabla esperada. */
export function leerRelacionDePagos(texto: string): { vigencia: number; pagado: number; saldo: number }[] | null {
  if (!/Vigencia\s+Capital\s+Int\.?\s*Mora/i.test(texto)) return null;
  return [...texto.matchAll(/^\s*((?:19|20)\d{2})\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*$/gm)]
    .map(m => ({ vigencia: Number(m[1]), pagado: pesos(m[5]), saldo: pesos(m[6]) }));
}

/** Declaraciones presentadas: la más reciente de cada vigencia, con su preimpreso y fecha. */
export function leerDeclaraciones(html: string): Map<number, { formulario: string; fecha: string | null }> {
  const por = new Map<number, { formulario: string; fecha: string | null }>();
  for (const fila of html.matchAll(/<tr[^>]*>([\s\S]*?)<\/tr>/gi)) {
    const c = [...fila[1].matchAll(/<td[^>]*>([\s\S]*?)<\/td>/gi)].map(x => x[1].replace(/<[^>]+>/g, "").replace(/&nbsp;/g, " ").trim());
    if (c.length < 6 || !/^\d{6,}$/.test(c[0]) || !/^(19|20)\d{2}$/.test(c[1])) continue;
    const vigencia = Number(c[1]), fecha = fechaPortal(c[5]), previa = por.get(vigencia);
    if (!previa || (fecha ?? "") > (previa.fecha ?? "")) por.set(vigencia, { formulario: c[0], fecha });
  }
  return por;
}

export function unirCordoba(pagos: { vigencia: number; pagado: number; saldo: number }[], declaraciones: Map<number, { formulario: string; fecha: string | null }>): VigenciaPortal[] {
  return pagos.map((p): VigenciaPortal => {
    const d = declaraciones.get(p.vigencia);
    return { vigencia: p.vigencia, valor: p.saldo, estado: p.saldo > 0 ? "en_mora" : "al_dia", vence: null, fechaPago: p.pagado > 0 ? d?.fecha ?? null : null, valorPagado: p.pagado || null, avaluo: null, formulario: p.pagado > 0 ? d?.formulario ?? null : null, proceso: null };
  }).sort((a, b) => b.vigencia - a.vigencia);
}

/** Consulta una placa. `vigencias` vacío = el portal no tiene el vehículo. */
async function consultar(portal: Portal, placa: string): Promise<{ vigencias: VigenciaPortal[]; certificadoPdf?: Buffer }> {
  const BASE = BASES[portal];
  let cookie = "";
  const pedir = async (ruta: string, init: { method?: "POST"; body?: string; referer?: string } = {}) => {
    const res = await undiciFetch(`${BASE}/${ruta}`, {
      dispatcher: dispatcher(), method: init.method ?? "GET", body: init.body,
      headers: { "user-agent": UA, ...(cookie ? { cookie } : {}), ...(init.referer ? { referer: `${BASE}/${init.referer}` } : {}), ...(init.body ? { "content-type": "application/x-www-form-urlencoded" } : {}) },
      signal: AbortSignal.timeout(45_000),
    });
    const nuevas = (res.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]);
    if (nuevas.length) cookie = nuevas.join("; ");
    return { status: res.status, cuerpo: Buffer.from(await res.arrayBuffer()) };
  };
  const inicio = await pedir("IUVA_001.jsp?Opcion=1");
  const csrf = /name="csrfToken" value="([^"]+)"/.exec(inicio.cuerpo.toString("utf8"))?.[1];
  if (inicio.status !== 200 || !csrf) throw new Error(`${portal}: inicio ${inicio.status}`);
  const ficha = await pedir("BuscarPlaca.do", { method: "POST", referer: "IUVA_001.jsp?Opcion=1", body: new URLSearchParams({ csrfToken: csrf, txt_NumPlaca: placa, opcionSeleccionada: "1", g_recaptcha_response: "" }).toString() });
  const html = ficha.cuerpo.toString("utf8");
  if (ficha.status !== 200) throw new Error(`${portal}: ficha ${ficha.status}`);
  const enlace = /href="(Estado_Cuenta\?[^"]+)"/.exec(html)?.[1];
  if (!enlace) {
    if (/Cilindraje/i.test(html)) throw new Error(`${portal}: ficha sin enlace al estado de cuenta`);
    return { vigencias: [] };
  }
  const estado = await pedir(enlace.replace(/&amp;/g, "&").replace(/ /g, "%20"), { referer: "BuscarPlaca.do" });
  if (estado.status !== 200 || estado.cuerpo.subarray(0, 5).toString() !== "%PDF-") throw new Error(`${portal}: estado de cuenta ${estado.status}`);
  const pagos = leerRelacionDePagos(await textoDePdf(estado.cuerpo));
  if (pagos === null) throw new Error(`${portal}: la relación de pagos no trae la tabla esperada`);
  const declaraciones = await pedir(`IUVA_DEC_001.jsp?txt_Num_Placa=${encodeURIComponent(placa)}&opcionSeleccionada=1`, { referer: "BuscarPlaca.do" });
  return {
    vigencias: unirCordoba(pagos, declaraciones.status === 200 ? leerDeclaraciones(declaraciones.cuerpo.toString("utf8")) : new Map()),
    certificadoPdf: estado.cuerpo,
  };
}

export const consultarCordoba = (placa: string) => consultar("Córdoba", placa);
export const consultarHuila = (placa: string) => consultar("Huila", placa);
