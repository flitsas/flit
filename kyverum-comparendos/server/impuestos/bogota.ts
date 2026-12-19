/**
 * Conector del impuesto vehicular de Bogotá (Secretaría Distrital de Hacienda, Oficina Virtual). Consulta por placa y
 * NIT de la empresa; el reCAPTCHA v2 lo resuelve CapSolver. Dice si la vigencia en curso está pagada o pendiente.
 * No se consulta ni se guarda ningún dato de personas: el NIT es el de la empresa propietaria.
 *
 * Flujo verificado el 2026-11-13: POST buscarInfo devuelve `nombreContribuyente`, `urlDownload` (factura) y, cuando
 * ya está pagada, `dataForm.errores[0].id_msj === "08"`.
 */
import { execFile } from "node:child_process";
import { resolverRecaptchaV2 } from "./capsolver";
import { pdfEstadoCuentaDepartamento } from "./certificadoPdf";
import type { EstadoImpuesto } from "@shared/impuestos";

const SITEKEY = "6LfZ2bUsAAAAAD7QUEXWj2JY1JJcphwSHfUJYatO"; // gitleaks:allow — clave pública del reCAPTCHA de la página de Hacienda de Bogotá
const PAGE = "https://nuevaoficinavirtual.shd.gov.co/bogota/es/descargaFacturaVA";
const BUSCAR = `${PAGE}/buscarInfo`;
const UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

export type VigenciaConsultada = { vigencia: number; valor: number | null; estado: EstadoImpuesto; vence: string | null; avaluo?: number | null; formulario?: string | null };
export type ResultadoBogota = { nombre: string | null; vigencias: VigenciaConsultada[]; certificadoPdf?: Buffer };

/**
 * Lee la factura pendiente (texto del PDF): avalúo, número de factura y el valor a pagar en la última fecha límite.
 * Cada fecha trae dos valores, con y sin aporte voluntario: se toma el menor, que es el del impuesto.
 * Forma verificada el 2026-11-13 con LNZ117 e IVW155.
 */
export function leerFactura(texto: string): { valor: number | null; vence: string | null; avaluo: number | null; formulario: string | null } {
  const pagos = [...texto.matchAll(/\(3900\)(\d{6,16})\(96\)(\d{4})(\d{2})(\d{2})/g)].map(m => ({ valor: Number(m[1]), dia: `${m[2]}-${m[3]}-${m[4]}` }));
  const vence = pagos.map(p => p.dia).sort().at(-1) ?? null;
  const valor = vence ? Math.min(...pagos.filter(p => p.dia === vence).map(p => p.valor)) : null;
  const avaluo = /AVAL[UÚ]O COMERCIAL\s+(?:VV\s+)?([\d.]+)/i.exec(texto)?.[1];
  const numero = /N[uú]mero:\s+(\d{10,25})/i.exec(texto)?.[1];
  return { valor: valor && valor > 0 ? valor : null, vence, avaluo: avaluo ? Number(avaluo.replace(/\./g, "")) || null : null, formulario: numero ?? null };
}

/** Texto de un PDF con `pdftotext` (poppler). Si la herramienta no está o falla, devuelve "": la factura queda sin detalle. */
export function textoDePdf(pdf: Buffer): Promise<string> {
  return new Promise(resolve => {
    const hijo = execFile("pdftotext", ["-layout", "-", "-"], { timeout: 15_000, maxBuffer: 2_000_000 }, (error, stdout) => resolve(error ? "" : stdout));
    hijo.on("error", () => resolve(""));
    hijo.stdin?.on("error", () => undefined);
    hijo.stdin?.end(pdf);
  });
}

const cookiesDe = (res: Response) => (res.headers.getSetCookie?.() ?? []).map(c => c.split(";")[0]).join("; ");

/**
 * Consulta el impuesto de Bogotá de una placa. El portal SOLO responde por la vigencia en curso: ignora el año que se
 * le pida (verificado el 2026-11-13: al pedir 2024 respondió «vigencia 2026 ya fue pagada»), y cada consulta exige su
 * propio captcha. Por eso se hace una sola consulta, la del año en curso, y solo se guarda lo que la respuesta afirma:
 * «08» = pagada; factura sin mensaje de error = pendiente. Cualquier otra respuesta no se guarda.
 */
/** Tipo de documento del portal de Bogotá por la letra del RUNT (N NIT, C cédula, E extranjería, P pasaporte, T tarjeta). */
const TIPO_BOGOTA: Record<string, string> = { N: "NIT", C: "CC", E: "CE", P: "PA", T: "TI" };

export async function consultarBogota(placa: string, nit: string, tipo = "N"): Promise<ResultadoBogota> {
  const tipoDoc = TIPO_BOGOTA[tipo];
  if (!tipoDoc) throw new Error(`Bogotá: tipo de documento sin equivalente (${tipo})`);
  const g = await fetch(PAGE, { headers: { "user-agent": UA }, signal: AbortSignal.timeout(20_000) });
  const cookie = cookiesDe(g);
  const token = await resolverRecaptchaV2(PAGE, SITEKEY);
  const anio = Number(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Bogota", year: "numeric" }).format(new Date()));
  const campos = { claveImpuesto: "0002", tipoDoc, numDoc: nit, claveObjeto: placa, anioGravable: String(anio), chkTratamientoDatos: "true", recaptchaResponse: token, "g-recaptcha-response": token };
  const res = await fetch(BUSCAR, {
    method: "POST",
    headers: { "content-type": "application/x-www-form-urlencoded", "user-agent": UA, "x-requested-with": "XMLHttpRequest", cookie },
    body: new URLSearchParams(campos).toString(),
    signal: AbortSignal.timeout(30_000),
  });
  if (!res.ok) throw new Error(`Bogotá respondió ${res.status}`);
  const data = (await res.json()) as { nombreContribuyente?: string; dataForm?: { anoGravable?: string; urlDownload?: string; errores?: { id_msj?: string | null }[] } };
  const nombre = data.nombreContribuyente?.trim() || null;
  // Sin contribuyente, el portal no reconoció la placa con ese NIT (o rechazó la consulta): no se guarda nada.
  if (!nombre || data.dataForm?.anoGravable !== String(anio)) return { nombre, vigencias: [] };
  const errores = data.dataForm?.errores ?? [];
  const idMsj = errores[0]?.id_msj ?? null;
  let estado: EstadoImpuesto | null = null;
  if (idMsj === "08") estado = "al_dia";
  else if (errores.every(item => !item.id_msj) && data.dataForm?.urlDownload) estado = "en_mora";
  if (!estado) return { nombre, vigencias: [] };
  if (estado === "al_dia") {
    const vigencias: VigenciaConsultada[] = [{ vigencia: anio, valor: 0, estado, vence: null }];
    const certificadoPdf = await pdfEstadoCuentaDepartamento({
      departamento: "BOGOTÁ D.C.",
      entidad: "Secretaría Distrital de Hacienda de Bogotá D.C. — Dirección Distrital de Impuestos de Bogotá (DIB)",
      portalUrl: PAGE,
      placa,
      propietario: nombre,
      documento: `${tipoDoc} ${nit}`,
      colorPrimario: "#7b1e26",
      vigencias,
    }).catch(() => undefined);
    return { nombre, vigencias, ...(certificadoPdf ? { certificadoPdf } : {}) };
  }
  // Pendiente: la factura trae el avalúo y el valor a pagar. Si no se puede leer, la vigencia queda «debe, sin valor».
  let factura: ReturnType<typeof leerFactura> = { valor: null, vence: null, avaluo: null, formulario: null };
  try {
    const pdf = await fetch(new URL(data.dataForm!.urlDownload!, PAGE), { headers: { "user-agent": UA, cookie }, signal: AbortSignal.timeout(30_000) });
    const cuerpo = Buffer.from(await pdf.arrayBuffer());
    if (pdf.ok && cuerpo.subarray(0, 5).toString() === "%PDF-") factura = leerFactura(await textoDePdf(cuerpo));
  } catch (error) { console.warn(`impuesto ${placa} (Bogotá): no se pudo leer la factura (${(error as Error).message})`); }
  return { nombre, vigencias: [{ vigencia: anio, estado, ...factura }] };
}
