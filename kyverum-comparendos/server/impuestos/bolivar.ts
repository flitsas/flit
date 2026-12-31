/**
 * Conector del impuesto vehicular de Bolívar (Gobernación de Bolívar). Consulta pública por placa, sin captcha, que
 * responde desde nuestros servidores. Flujo verificado el 2026-11-13: GET de la página da la cookie de sesión y el
 * token CSRF; POST consultar-vehiculo devuelve JSON `{declaraciones, type, message, success, html}`. Una placa que no
 * está matriculada allí responde `success:false, message:"Vehiculo no encontrado"`.
 *
 * No se usa ningún dato de personas: la consulta es solo por placa.
 */
import type { EstadoImpuesto } from "@shared/impuestos";
import type { DatosVehiculo } from "./antioquia";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";

const ORIGIN = "https://impuestos.bolivar.gov.co";
const PAGE = `${ORIGIN}/gobol_web/liquidaciones`;
const BUSCAR = `${PAGE}/consultar-vehiculo`;
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

export type VigenciaConsultada = { vigencia: number; valor: number | null; estado: EstadoImpuesto; vence: string | null };
export type ResultadoPortal = { nombre: string | null; vigencias: VigenciaConsultada[]; certificadoPdf?: Buffer };

const cookiesDe = (res: Response) => (res.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]).join("; ");
const numero = (v: unknown): number | null => { const n = typeof v === "number" ? v : typeof v === "string" ? Number(v.replace(/[$.\s]/g, "").replace(",", ".")) : NaN; return Number.isFinite(n) && n >= 0 && n < 1e10 ? n : null; };
const anio = (v: unknown): number | null => { const n = Number(String(v).slice(0, 4)); return Number.isInteger(n) && n >= 1990 && n <= new Date().getUTCFullYear() + 1 ? n : null; };

/** De una declaración (una vigencia) saca el año, el saldo y el estado, tolerando los nombres de campo del portal. */
function vigenciaDe(dec: Record<string, unknown>): VigenciaConsultada | null {
  const campos = Object.entries(dec);
  const año = anio(dec.vigencia ?? dec.anio ?? dec.ano ?? dec.periodo ?? dec.year ?? campos.map(([, v]) => v).find(v => anio(v) !== null));
  if (año === null) return null;
  const saldo = numero(dec.saldo ?? dec.valor ?? dec.total ?? dec.valor_total ?? dec.neto ?? dec.valorTotal ?? dec.deuda);
  const texto = JSON.stringify(dec).toUpperCase();
  const estado: EstadoImpuesto = /COACTIV|EMBARG|EJECU/.test(texto) ? "en_cobro" : saldo === 0 || /PAGAD|PAZ Y SALVO/.test(texto) ? "al_dia" : "en_mora";
  return { vigencia: año, valor: estado === "al_dia" ? 0 : saldo, estado, vence: null };
}

export async function consultarBolivar(placa: string, documento?: string, datos?: DatosVehiculo): Promise<ResultadoPortal> {
  const g = await fetch(PAGE, { headers: { "user-agent": UA }, signal: AbortSignal.timeout(20_000) });
  const cookie = cookiesDe(g);
  const html = await g.text();
  const csrf = html.match(/name="csrf-token"\s+content="([^"]+)"/)?.[1] ?? html.match(/name="_token"[^>]*value="([^"]+)"/)?.[1] ?? "";
  const res = await fetch(BUSCAR, {
    method: "POST",
    headers: { "content-type": "application/x-www-form-urlencoded", "user-agent": UA, "x-requested-with": "XMLHttpRequest", "x-csrf-token": csrf, cookie, origin: ORIGIN, referer: PAGE },
    body: new URLSearchParams({ _token: csrf, placa, fecha_consulta: "" }).toString(),
    signal: AbortSignal.timeout(25_000),
  });
  if (!res.ok) throw new Error(`Bolívar respondió ${res.status}`);
  const data = (await res.json()) as { declaraciones?: unknown; success?: boolean; message?: string };
  // «No encontrado» no es un error: el vehículo no está matriculado en Bolívar. Se devuelve sin vigencias.
  if (data.success === false || !Array.isArray(data.declaraciones)) return { nombre: null, vigencias: [] };
  const vigencias = (data.declaraciones as Record<string, unknown>[]).map(vigenciaDe).filter((v): v is VigenciaConsultada => v !== null);
  const certificadoPdf = vigencias.length > 0 && vigencias.every(v => v.estado === "al_dia")
    ? await pdfEstadoCuentaDepartamento({
        departamento: "BOLÍVAR",
        entidad: "Gobernación de Bolívar — Secretaría de Hacienda Departamental — Dirección de Ingresos",
        portalUrl: PAGE,
        placa,
        propietario: datos?.propietario,
        documento,
        modelo: datos?.modelo,
        organismo: datos?.organismo,
        colorPrimario: "#1b4f72",
        vigencias,
      }).catch(() => undefined)
    : undefined;
  return { nombre: null, vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
}
