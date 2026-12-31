/**
 * Conector del impuesto vehicular de Antioquia (Gobernación, Secretaría de Hacienda). Consulta por placa y NIT de la
 * empresa propietaria. El NIT va CON dígito de verificación: sin él el portal responde «placa no encontrada» aun cuando
 * el vehículo es de la empresa (verificado el 2026-11-13 con LLU730 y GRL641: 890903938 → 8, 8909039388 → 1).
 * Si con dígito no aparece, se intenta sin él antes de concluir que el portal no tiene el vehículo.
 *
 * Flujo verificado el 2026-11-13:
 *  1. obtenerCuestionarioEstadoCuenta {placa, idTipoIdentificacion: 2 (NIT), identificacion} con el token del captcha
 *     en la cabecera `captcha`. Responde `estadoService.codigoEstado` (1 bien, 7 documento inválido, 8 no encontrado),
 *     una `referencia` y tres preguntas con opciones: modelo, municipio del organismo de tránsito y nombre del propietario.
 *  2. validarCuestionarioEstadoCuenta: se responde con los datos de la propia flota (modelo y organismo que trae la
 *     verificación del vehículo, y el nombre de la empresa). Las demás opciones del cuestionario son nombres de terceros:
 *     no se registran ni se guardan.
 *  3. consultarEstadoCuentaVehiculoHomePublico: estado de cuenta con `listaDetallePagos` (vigencia, formulario, avalúo,
 *     total pagado, fecha de pago en milisegundos), `listaVigenciasAdeudas`, `listaProcesoFiscal` y `listaBloqueo`.
 */
import type { VigenciaPortal } from "@shared/impuestos";
import { digitoVerificacion } from "../simit";
import { resolverTurnstile } from "./capsolver";
import { pdfEstadoCuentaAntioquia, type DatosEstadoCuentaAntioquia } from "./certificadoPdf";

const ORIGIN = "https://www.vehiculosantioquia.com.co";
const PAGE = `${ORIGIN}/impuestosweb/`;
const BASE = `${ORIGIN}/raiz-backimpuestosweb/backimpuestosweb/ConsultarEstadoCuentaImpAntioquia`;
const SITEKEY = "0x4AAAAAACJy_BR2tRNN1cnv";
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
const NIT = 2;

export type DatosVehiculo = { modelo: number | string | null; organismo: string | null; propietario: string };
type Pregunta = { opcionesPregunta?: unknown[] } | null | undefined;
export type Cuestionario = { estadoService?: { codigoEstado?: number }; referencia?: number | string; preguntaModelo?: Pregunta; preguntaOrganismoTransito?: Pregunta; preguntaNombrePropietario?: Pregunta };
type Pago = { vigencia?: number | string; formularioLiquidacion?: string | number; avaluoComercial?: number; totalPagar?: number; fechaPago?: number | string };
type Adeudada = Record<string, unknown> & { vigencia?: number | string };
type Proceso = { vigencia?: number | string; descripcionProcesoFiscal?: string };
type EstadoCuenta = { estadoCuenta?: { avaluoComercial?: number; vigencia?: number } | null; listaDetallePagos?: Pago[] | null; listaVigenciasAdeudas?: Adeudada[] | null; listaProcesoFiscal?: Proceso[] | null };

export const sinTildes = (s: unknown) => String(s ?? "").normalize("NFD").replace(/[̀-ͯ]/g, "").toUpperCase().replace(/[^A-Z0-9 ]+/g, " ").replace(/\s+/g, " ").trim();
const opciones = (p: Pregunta) => (Array.isArray(p?.opcionesPregunta) ? p.opcionesPregunta.map(String) : []);
const SOCIEDAD = /\b(S ?A ?S|S ?A|LTDA|S ?EN ?C|SOCIEDAD|COMPANIA|CIA)\b/g;
const nucleo = (s: unknown) => sinTildes(s).replace(SOCIEDAD, " ").replace(/\s+/g, " ").trim();

/** Elige las respuestas del cuestionario con los datos de la flota. `null` en la que no tenga una opción que coincida. */
export function responder(c: Cuestionario, datos: DatosVehiculo) {
  const modelo = opciones(c.preguntaModelo).find(o => o.trim() === String(datos.modelo ?? "").trim()) ?? null;
  // El organismo de la verificación se llama «STRIA TTOyTTE MCPAL SABANETA»; la opción es el municipio («SABANETA»).
  // En el Valle la opción es el organismo completo con el departamento entre paréntesis («STRIA TTOyTTE PALMIRA (VALLE
  // DEL CAUCA)») y también aparece «PALMIRA (VALLE DEL CAUCA)»: gana la que coincide entera, luego la más larga.
  const organismo = sinTildes(datos.organismo);
  const sinDepartamento = (o: string) => sinTildes(o.replace(/\s*\([^)]*\)\s*$/, ""));
  const municipio = opciones(c.preguntaOrganismoTransito)
    .filter(o => sinDepartamento(o) && (organismo === sinDepartamento(o) || organismo.endsWith(` ${sinDepartamento(o)}`)))
    .sort((a, b) => Number(sinDepartamento(b) === organismo) - Number(sinDepartamento(a) === organismo) || b.length - a.length)[0] ?? null;
  const propia = nucleo(datos.propietario);
  const nombres = opciones(c.preguntaNombrePropietario);
  const exacto = nombres.filter(o => nucleo(o) === propia);
  const primera = propia.split(" ")[0] ?? "";
  const parecido = primera.length >= 5 ? nombres.filter(o => nucleo(o).split(" ")[0] === primera) : [];
  const propietario = exacto.length === 1 ? exacto[0] : parecido.length === 1 ? parecido[0] : null;
  return { respuestaModelo: modelo, respuestaOrganismoTransito: municipio, respuestaNombrePropietario: propietario };
}

/** Fecha del portal (milisegundos o texto) como AAAA-MM-DD en hora de Bogotá. */
export function fechaAntioquia(valor: unknown): string | null {
  if (typeof valor === "number" && Number.isFinite(valor) && valor > 0) return new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date(valor));
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(String(valor ?? ""));
  return m ? `${m[1]}-${m[2]}-${m[3]}` : null;
}

const numero = (v: unknown): number | null => (typeof v === "number" && Number.isFinite(v) ? v : typeof v === "string" && /^\d+(\.\d+)?$/.test(v.trim()) ? Number(v) : null);
/** El saldo de una vigencia adeudada si el portal lo trae; si no, `null` (se muestra «debe, sin valor»). */
const saldoDe = (a: Adeudada): number | null => {
  for (const k of ["totalPagar", "valorTotal", "saldo", "valorDeuda", "total", "valor"]) { const n = numero(a[k]); if (n !== null) return n; }
  return null;
};

/** Convierte el estado de cuenta en vigencias. Lo adeudado manda sobre lo pagado; un proceso fiscal lo vuelve cobro. */
export function leerEstadoCuenta(d: EstadoCuenta): VigenciaPortal[] {
  const por = new Map<number, VigenciaPortal>();
  for (const p of d.listaDetallePagos ?? []) {
    const vigencia = Number(p.vigencia);
    if (!Number.isInteger(vigencia) || vigencia < 1990) continue;
    const fecha = fechaAntioquia(p.fechaPago), previo = por.get(vigencia);
    // Una vigencia puede tener más de un pago (liquidación y corrección): se suman y queda la fecha más reciente.
    const valorPagado = (previo?.valorPagado ?? 0) + (numero(p.totalPagar) ?? 0);
    const reciente = !previo?.fechaPago || (fecha ?? "") >= previo.fechaPago;
    por.set(vigencia, {
      vigencia, valor: 0, estado: "al_dia", vence: null, valorPagado: valorPagado || null,
      fechaPago: reciente ? fecha : previo!.fechaPago ?? null,
      avaluo: reciente ? numero(p.avaluoComercial) ?? previo?.avaluo ?? null : previo!.avaluo ?? null,
      formulario: reciente && p.formularioLiquidacion != null ? String(p.formularioLiquidacion) : previo?.formulario ?? null,
      proceso: null,
    });
  }
  const procesos = new Map((d.listaProcesoFiscal ?? []).map(p => [Number(p.vigencia), (p.descripcionProcesoFiscal ?? "").trim() || "Proceso fiscal"] as const));
  for (const a of d.listaVigenciasAdeudas ?? []) {
    const vigencia = Number(a.vigencia);
    if (!Number.isInteger(vigencia) || vigencia < 1990) continue;
    const pago = por.get(vigencia), proceso = procesos.get(vigencia) ?? null;
    por.set(vigencia, {
      vigencia, valor: saldoDe(a), estado: proceso ? "en_cobro" : "en_mora", vence: null, proceso,
      fechaPago: pago?.fechaPago ?? null, valorPagado: pago?.valorPagado ?? null, formulario: pago?.formulario ?? null,
      avaluo: pago?.avaluo ?? (vigencia === d.estadoCuenta?.vigencia ? numero(d.estadoCuenta?.avaluoComercial) : null),
    });
  }
  return [...por.values()].sort((a, b) => b.vigencia - a.vigencia);
}

class Sesion {
  private cookie = "";
  async post<T>(ruta: string, body: unknown, captcha: boolean): Promise<{ status: number; data: T }> {
    const res = await fetch(`${BASE}/${ruta}`, {
      method: "POST",
      headers: { "content-type": "application/json", "user-agent": UA, origin: ORIGIN, referer: PAGE, ...(captcha ? { captcha: await resolverTurnstile(PAGE, SITEKEY) } : {}), ...(this.cookie ? { cookie: this.cookie } : {}) },
      body: JSON.stringify(body),
      signal: AbortSignal.timeout(45_000),
    });
    const nuevas = (res.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]);
    if (nuevas.length) this.cookie = nuevas.join("; ");
    const texto = await res.text();
    let data: unknown = null;
    try { data = JSON.parse(texto); } catch { /* respuesta no JSON */ }
    return { status: res.status, data: data as T };
  }
}

/**
 * Tipos de documento del portal, en el orden de su lista (TipoIdentificacion en core.js): cédula, NIT, extranjería,
 * tarjeta de identidad, pasaporte. El NIT (2) está verificado con placas reales (13/11/2026); los demás se infieren de
 * ese orden. Con un tipo errado el portal no entrega cuestionario y la consulta termina en error, nunca en «al día».
 * La clave es la letra del RUNT: N NIT, C cédula, E extranjería, T tarjeta de identidad, P pasaporte.
 */
export const TIPO_PORTAL: Record<string, number> = { C: 1, N: NIT, E: 3, T: 4, P: 5 };

/**
 * Consulta una placa con el documento del propietario. `vigencias` vacío = el portal no tiene el vehículo con ese
 * documento (un NIT se prueba con y sin dígito de verificación).
 */
export async function consultarAntioquia(placa: string, documento: string, datos: DatosVehiculo, tipo = "N"): Promise<{ vigencias: VigenciaPortal[]; certificadoPdf?: Buffer }> {
  const idTipo = TIPO_PORTAL[tipo];
  if (!idTipo) throw new Error(`Antioquia: tipo de documento sin equivalente (${tipo})`);
  for (const identificacion of idTipo === NIT ? [`${documento}${digitoVerificacion(documento)}`, documento] : [documento]) {
    const sesion = new Sesion();
    const q = await sesion.post<Cuestionario>("obtenerCuestionarioEstadoCuenta", { placa, idTipoIdentificacion: idTipo, identificacion }, true);
    const codigo = q.data?.estadoService?.codigoEstado;
    if (codigo === 8 || codigo === 7) continue;
    if (q.status !== 200 || codigo !== 1 || q.data?.referencia == null) throw new Error(`Antioquia: cuestionario ${q.status}/${codigo ?? "sin código"}`);
    const respuestas = responder(q.data, datos);
    const falta = Object.entries(respuestas).filter(([, v]) => v === null).map(([k]) => k.replace("respuesta", ""));
    if (falta.length) throw new Error(`Antioquia: sin respuesta para ${falta.join(", ")}`);
    const v = await sesion.post<{ codigo?: number }>("validarCuestionarioEstadoCuenta", { respuestas, tipoDocumento: idTipo, numeroDocumento: identificacion, idEstadoCuenta: q.data.referencia, placa }, false);
    if (v.status !== 200 || v.data?.codigo !== 1) throw new Error(`Antioquia: cuestionario no aceptado ${v.status}/${v.data?.codigo ?? "sin código"}`);
    const e = await sesion.post<EstadoCuenta & DatosEstadoCuentaAntioquia>("consultarEstadoCuentaVehiculoHomePublico", { placa, informacionDeclarante: { idsolicitante: identificacion, idTipoIdentificacion: idTipo } }, true);
    if (e.status !== 200 || !e.data?.estadoCuenta) throw new Error(`Antioquia: estado de cuenta ${e.status}`);
    const vigencias = leerEstadoCuenta(e.data);
    const certificadoPdf = vigencias.length > 0 ? await pdfEstadoCuentaAntioquia(e.data, { placa, documento: identificacion, tipo, datos }).catch(() => undefined) : undefined;
    return { vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
  }
  return { vigencias: [] };
}
