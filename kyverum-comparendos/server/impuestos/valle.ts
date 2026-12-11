/**
 * Conector del impuesto vehicular del Valle del Cauca (Gobernación, Rentas Departamentales). Mismo operador que
 * Antioquia, con otras rutas. Solo responde desde Colombia (va por la salida colombiana) y, al contrario que Antioquia,
 * reconoce el NIT SIN dígito de verificación: con dígito responde «documento inválido» (código 7). Se prueban las dos
 * formas, primero sin dígito. Flujo verificado el 2026-11-13 con LQM344:
 *  1. GET SeguridadPublica/GenerarToken: deja la cookie de sesión pública que exigen las demás rutas.
 *  2. POST CuestionarioSeguridad/ObtenerCuestionario {placa, idTipoIdentificacion: 2, identificacion} (captcha en cabecera).
 *  3. POST CuestionarioSeguridad/ValidarPreguntas {placa, respuestaCuestionario} → 204. Se responde con los datos de la
 *     flota; las demás opciones son nombres de terceros y no se registran.
 *  4. POST ConsultarEstadoCuenta/consultarEstadoCuentaFront → `listEstadoCuenta[].listVigenciasAdeudadas`.
 *  5. POST ConsultarEstadoCuenta/consultarDetalleFront → `listaDetallePago` (vigencia, formulario, avalúo, totalPago,
 *     fechaPago dd/mm/aaaa) y `listProcesosFiscales`.
 * De la respuesta solo se leen vigencias, valores y fechas: los datos de propietarios no se tocan.
 */
import { fetch as undiciFetch } from "undici";
import type { VigenciaPortal } from "@shared/impuestos";
import { digitoVerificacion } from "../simit";
import { TIPO_PORTAL, responder, type Cuestionario, type DatosVehiculo } from "./antioquia";
import { resolverTurnstile } from "./capsolver";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";
import { dispatcher, fechaPortal } from "./cundinamarca";

const ORIGIN = "https://www.vehiculosvalle.com.co";
const PAGE = `${ORIGIN}/impuestosweb/`;
const BASE = `${ORIGIN}/raiz-backimpuestosweb/backimpuestosweb`;
const SITEKEY = "0x4AAAAAACYj_7OTV_Uy7iiG";
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
const NIT = 2, CONSULTAS_PORTAL = 14;

type Pago = { vigencia?: number | string; formularioLiquidacion?: string | number | null; avaluo?: number | null; totalPago?: number | null; fechaPago?: string | null; pagoAnulado?: unknown; fechaAnulacion?: unknown };
type Adeudada = Record<string, unknown> & { vigencia?: number | string };
type Proceso = Record<string, unknown> & { vigencia?: number | string };
export type EstadoValle = { listEstadoCuenta?: { listVigenciasAdeudadas?: Adeudada[] | null }[] | null };
export type DetalleValle = { listaDetallePago?: Pago[] | null; listProcesosFiscales?: Proceso[] | null };

const numero = (v: unknown): number | null => (typeof v === "number" && Number.isFinite(v) ? v : null);
const saldoDe = (a: Adeudada): number | null => {
  for (const k of ["totalPagar", "valorTotal", "saldoPagar", "saldo", "valor"]) { const n = numero(a[k]); if (n !== null && n > 0) return n; }
  return null;
};

/** Une lo pagado con lo adeudado. Un pago anulado no cuenta; lo adeudado manda; un proceso fiscal lo vuelve cobro. */
export function leerValle(estado: EstadoValle, detalle: DetalleValle): VigenciaPortal[] {
  const por = new Map<number, VigenciaPortal>();
  for (const p of detalle.listaDetallePago ?? []) {
    const vigencia = Number(p.vigencia);
    if (!Number.isInteger(vigencia) || vigencia < 1990 || p.pagoAnulado === true || p.pagoAnulado === "S" || p.fechaAnulacion) continue;
    const fecha = fechaPortal(p.fechaPago ?? undefined), previo = por.get(vigencia);
    const reciente = !previo?.fechaPago || (fecha ?? "") >= previo.fechaPago;
    por.set(vigencia, {
      vigencia, valor: 0, estado: "al_dia", vence: null, proceso: null,
      valorPagado: ((previo?.valorPagado ?? 0) + (numero(p.totalPago) ?? 0)) || null,
      fechaPago: reciente ? fecha : previo!.fechaPago ?? null,
      avaluo: reciente ? numero(p.avaluo) ?? previo?.avaluo ?? null : previo!.avaluo ?? null,
      formulario: reciente && p.formularioLiquidacion != null ? String(p.formularioLiquidacion) : previo?.formulario ?? null,
    });
  }
  const procesos = new Map((detalle.listProcesosFiscales ?? []).map(p => [Number(p.vigencia), String(p.descripcionProcesoFiscal ?? p.descripcionProceso ?? p.nombreProceso ?? "").trim() || "Proceso fiscal"] as const));
  for (const cuenta of estado.listEstadoCuenta ?? []) for (const a of cuenta.listVigenciasAdeudadas ?? []) {
    const vigencia = Number(a.vigencia);
    if (!Number.isInteger(vigencia) || vigencia < 1990) continue;
    const pago = por.get(vigencia), proceso = procesos.get(vigencia) ?? null;
    por.set(vigencia, { vigencia, valor: saldoDe(a), estado: proceso ? "en_cobro" : "en_mora", vence: null, proceso, fechaPago: pago?.fechaPago ?? null, valorPagado: pago?.valorPagado ?? null, avaluo: pago?.avaluo ?? null, formulario: pago?.formulario ?? null });
  }
  return [...por.values()].sort((a, b) => b.vigencia - a.vigencia);
}

class Sesion {
  private cookies = new Map<string, string>();
  async pedir<T>(method: "GET" | "POST", ruta: string, body?: unknown, captcha = false): Promise<{ status: number; data: T | null }> {
    const res = await undiciFetch(`${BASE}/${ruta}`, {
      dispatcher: dispatcher(), method,
      headers: { "content-type": "application/json", "user-agent": UA, origin: ORIGIN, referer: PAGE, ...(captcha ? { captcha: await resolverTurnstile(PAGE, SITEKEY) } : {}), ...(this.cookies.size ? { cookie: [...this.cookies].map(([k, v]) => `${k}=${v}`).join("; ") } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(45_000),
    });
    for (const c of res.headers.getSetCookie?.() ?? []) { const par = c.split(";")[0], i = par.indexOf("="); if (i > 0) this.cookies.set(par.slice(0, i), par.slice(i + 1)); }
    const texto = await res.text();
    let data: T | null = null;
    try { data = texto ? (JSON.parse(texto) as T) : null; } catch { /* respuesta no JSON */ }
    return { status: res.status, data };
  }
}

/** Consulta una placa. `vigencias` vacío = el portal no tiene el vehículo con ese NIT (sin ni con dígito). */
export async function consultarValle(placa: string, nit: string, datos: DatosVehiculo, tipo = "N"): Promise<{ vigencias: VigenciaPortal[]; certificadoPdf?: Buffer }> {
  // Misma plataforma que Antioquia: los mismos códigos de tipo de documento (la cédula, 1, verificada allá el 24/11/2026).
  const idTipo = TIPO_PORTAL[tipo];
  if (!idTipo) throw new Error(`Valle: tipo de documento sin equivalente (${tipo})`);
  for (const identificacion of idTipo === NIT ? [nit, `${nit}${digitoVerificacion(nit)}`] : [nit]) {
    const sesion = new Sesion();
    const token = await sesion.pedir("GET", "SeguridadPublica/GenerarToken");
    if (token.status !== 200) throw new Error(`Valle: sesión pública ${token.status}`);
    const q = await sesion.pedir<Cuestionario>("POST", "CuestionarioSeguridad/ObtenerCuestionario", { placa, idTipoIdentificacion: idTipo, identificacion }, true);
    const codigo = q.data?.estadoService?.codigoEstado;
    if (codigo === 7 || codigo === 8) continue;
    if (q.status !== 200 || codigo !== 1) throw new Error(`Valle: cuestionario ${q.status}/${codigo ?? "sin código"}`);
    const respuestas = responder(q.data!, datos);
    const falta = Object.entries(respuestas).filter(([, v]) => v === null).map(([k]) => k.replace("respuesta", ""));
    if (falta.length) throw new Error(`Valle: sin respuesta para ${falta.join(", ")}`);
    const v = await sesion.pedir("POST", "CuestionarioSeguridad/ValidarPreguntas", { placa, respuestaCuestionario: { ...respuestas, referencia: q.data!.referencia ?? 0 } }, true);
    if (v.status !== 204 && v.status !== 200) throw new Error(`Valle: cuestionario no aceptado ${v.status}`);
    const consulta = { placa, idTipoIdentificacion: idTipo, identificacion, idConfigConsumoQloudsi: CONSULTAS_PORTAL };
    const e = await sesion.pedir<EstadoValle & { estadoService?: { codigoEstado?: number } }>("POST", "ConsultarEstadoCuenta/consultarEstadoCuentaFront", consulta, true);
    if (e.status !== 200 || e.data?.estadoService?.codigoEstado !== 1) throw new Error(`Valle: estado de cuenta ${e.status}/${e.data?.estadoService?.codigoEstado ?? "sin código"}`);
    const d = await sesion.pedir<DetalleValle>("POST", "ConsultarEstadoCuenta/consultarDetalleFront", consulta, true);
    if (d.status !== 200 || !d.data) throw new Error(`Valle: detalle ${d.status}`);
    const vigencias = leerValle(e.data, d.data);
    let certificadoPdf: Buffer | undefined;
    if (vigencias.length > 0 && vigencias.every(vig => vig.estado === "al_dia")) {
      const rep = await sesion.pedir<{ archivo?: string | null }>("POST", "ConsultarEstadoCuenta/obtenerReporteEstadoDeCuentaFront", consulta, true).catch(() => null);
      if (rep?.status === 200 && rep.data?.archivo) {
        const buf = Buffer.from(rep.data.archivo, "base64");
        if (buf.subarray(0, 5).toString() === "%PDF-") certificadoPdf = buf;
      }
      if (!certificadoPdf) {
        certificadoPdf = await pdfEstadoCuentaDepartamento({
          departamento: "VALLE DEL CAUCA",
          entidad: "Gobernación del Valle del Cauca — Unidad Administrativa Especial de Impuestos, Rentas y Gestión Tributaria",
          portalUrl: "https://www.vehiculosvalle.com.co/impuestosweb/",
          placa,
          propietario: datos.propietario,
          documento: identificacion,
          modelo: datos.modelo,
          organismo: datos.organismo,
          colorPrimario: "#0d5c75",
          vigencias,
        }).catch(() => undefined);
      }
    }
    return { vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
  }
  return { vigencias: [] };
}
