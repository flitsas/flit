/**
 * Consulta pública del estado de cuenta en SIMIT (Federación Colombiana de Municipios), por placa.
 * Es la misma consulta que hace la página pública: primero se resuelve la prueba de trabajo que la página exige
 * (un cálculo SHA-256) y luego se envía la consulta. No hay inicio de sesión ni se salta ningún control.
 * SIMIT solo lista lo que está pendiente: un comparendo que no aparece pudo ser pagado, prescrito o revocado,
 * y la fuente no dice cuál. Por eso «ya no figura» es un estado propio y no se rotula como pagado.
 */
import { createHash } from "node:crypto";
import type { Estado } from "@shared/estados";

const CHALLENGE_URL = "https://qxcaptcha.fcm.org.co/api.php";
const QUERY_URL = "https://consultasimit.fcm.org.co/simit/microservices/estado-cuenta-simit/estadocuenta/consulta";
const HEADERS = {
  Origin: "https://www.fcm.org.co",
  Referer: "https://www.fcm.org.co/",
  "User-Agent": "Mozilla/5.0 (compatible; seguimiento-comparendos/0.1)",
};

export class SimitError extends Error {}

function isPrime(n: number): boolean {
  if (n < 2) return false;
  if (n % 2 === 0) return n === 2;
  for (let d = 3; d * d <= n; d += 2) if (n % d === 0) return false;
  return true;
}

/** Busca un número primo cuyo SHA-256, junto con la pregunta y la hora, empiece por 0000 (lo mismo que hace la página). */
export function solve(question: string, time: number): { question: string; time: number; nonce: number } {
  for (let nonce = 3; nonce < 50_000_000; nonce += 2) {
    if (!isPrime(nonce)) continue;
    const candidate = { question, time, nonce };
    if (createHash("sha256").update(JSON.stringify(candidate)).digest("hex").startsWith("0000")) return candidate;
  }
  throw new SimitError("no se encontró solución a la prueba de trabajo");
}

async function challenge(): Promise<string> {
  const response = await fetch(CHALLENGE_URL, {
    method: "POST",
    headers: { ...HEADERS, "Content-Type": "application/x-www-form-urlencoded" },
    body: "endpoint=question",
    signal: AbortSignal.timeout(20_000),
  });
  const body = (await response.json().catch(() => null)) as { error?: boolean; data?: { question?: string } } | null;
  const question = body?.data?.question;
  if (!response.ok || body?.error || typeof question !== "string" || !/^[0-9a-f]{16,64}$/i.test(question)) {
    throw new SimitError(`la prueba de trabajo respondió ${response.status}`);
  }
  return question;
}

export type Multa = {
  numeroComparendo?: string | null;
  placa?: string | null;
  valor?: number | null;
  valorPagar?: number | null;
  estadoComparendo?: string | null;
  idEstadoComparendo?: number | null;
  estadoCartera?: string | null;
  idEstadoCartera?: number | null;
  numeroResolucion?: string | null;
  fechaResolucion?: string | null;
  nroCoactivo?: string | null;
  fechaCoactivo?: string | null;
  fechaComparendo?: string | null;
  fechaNotificacion?: string | null;
  organismoTransito?: string | null;
  consecutivoComparendo?: number | null;
  comparendoElectronico?: boolean | null;
  estadoPago?: string | null;
  referenciaPago?: string | null;
  impreso?: boolean | null;
  poseeCurso?: string | null;
  infracciones?: { codigoInfraccion?: string | null; descripcionInfraccion?: string | null; valorInfraccion?: number | null }[] | null;
};

/** Curso pedagógico reportado para un comparendo. No se guarda el nombre ni el documento de nadie. */
export type Curso = { numero: string; curso: string; fecha: string | null; estado: string | null; ciudad: string | null; centro: string | null };
export type EstadoCuenta = { multas: Multa[]; huella: string; cursos?: Curso[] };

/**
 * Paz y salvo según el propio SIMIT, por placa o por documento de una persona (el mismo campo de la página pública).
 * `pazSalvo` es la marca que devuelve la fuente; `multas`, lo que tiene pendiente. Lanza SimitError ante una respuesta
 * sin esa forma: un error nunca se lee como paz y salvo.
 */
export async function consultarPazSalvo(filtro: string): Promise<{ pazSalvo: boolean; multas: Multa[]; huella: string }> {
  if (!/^[A-Z0-9]{4,15}$/.test(filtro)) throw new SimitError("filtro inválido");
  const solution = solve(await challenge(), Math.floor(Date.now() / 1000));
  const response = await fetch(QUERY_URL, {
    method: "POST",
    headers: { ...HEADERS, "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify({ filtro, reCaptchaDTO: { response: JSON.stringify([solution]), consumidor: "1" } }),
    signal: AbortSignal.timeout(30_000),
  });
  const text = await response.text();
  if (!response.ok) throw new SimitError(`la consulta respondió ${response.status}`);
  let body: { multas?: unknown; pazSalvo?: unknown };
  try {
    body = JSON.parse(text);
  } catch {
    throw new SimitError("la consulta no devolvió JSON");
  }
  if (!Array.isArray(body.multas) || typeof body.pazSalvo !== "boolean") throw new SimitError("la respuesta no tiene la forma esperada");
  return { pazSalvo: body.pazSalvo, multas: body.multas as Multa[], huella: createHash("sha256").update(text).digest("hex") };
}

/** Consulta una placa. Lanza SimitError si la respuesta no tiene la forma esperada: nunca se confunde un error con «sin multas». */
export async function consultarPlaca(placa: string): Promise<EstadoCuenta> {
  if (!/^[A-Z0-9]{4,8}$/.test(placa)) throw new SimitError(`placa inválida: ${placa}`);
  const solution = solve(await challenge(), Math.floor(Date.now() / 1000));
  const response = await fetch(QUERY_URL, {
    method: "POST",
    headers: { ...HEADERS, "Content-Type": "application/json", Accept: "application/json" },
    body: JSON.stringify({ filtro: placa, reCaptchaDTO: { response: JSON.stringify([solution]), consumidor: "1" } }),
    signal: AbortSignal.timeout(30_000),
  });
  const text = await response.text();
  if (!response.ok) throw new SimitError(`la consulta respondió ${response.status}`);
  let body: { multas?: unknown; paramEntradaPlaca?: unknown; pazSalvo?: unknown };
  try {
    body = JSON.parse(text);
  } catch {
    throw new SimitError("la consulta no devolvió JSON");
  }
  if (!Array.isArray(body.multas) || body.paramEntradaPlaca !== true || typeof body.pazSalvo !== "boolean") {
    throw new SimitError("la respuesta no tiene la forma esperada");
  }
  return { multas: body.multas as Multa[], huella: createHash("sha256").update(text).digest("hex") };
}

/** Códigos de cartera de SIMIT: 12 cobro coactivo; 2, 14 y 19 acuerdo de pago (vigente, en mora o por incumplir). */
export function estadoDe(multa: Multa): Estado {
  if (multa.idEstadoCartera === 12 || multa.nroCoactivo) return "en_cobro";
  if (multa.idEstadoCartera === 2 || multa.idEstadoCartera === 14 || multa.idEstadoCartera === 19) return "acuerdo_pago";
  return "vigente";
}

/** Lo que se guarda de una multa como evidencia. No incluye el nombre ni el documento de nadie. */
export function evidencia(multa: Multa): Record<string, unknown> {
  const keep: (keyof Multa)[] = [
    "numeroComparendo", "placa", "valor", "valorPagar", "estadoComparendo", "idEstadoComparendo", "estadoCartera", "idEstadoCartera",
    "numeroResolucion", "fechaResolucion", "nroCoactivo", "fechaCoactivo", "fechaComparendo", "fechaNotificacion", "organismoTransito",
    "consecutivoComparendo",
  ];
  return { ...Object.fromEntries(keep.map(key => [key, multa[key] ?? null])), valorInfraccion: valorInfraccion(multa) };
}

/** Señales de pago de una multa pendiente: pago en línea en curso, liquidación generada y curso. */
export function senales(multa: Multa): Record<string, string | boolean> {
  const out: Record<string, string | boolean> = {};
  const texto = (value: unknown) => (typeof value === "string" && value.trim() ? value.trim().slice(0, 60) : null);
  const estado = texto(multa.estadoPago), referencia = texto(multa.referenciaPago);
  if (estado) out.estadoPago = estado;
  if (referencia) out.referenciaPago = referencia;
  if (multa.impreso === true) out.impreso = true;
  if (texto(multa.poseeCurso) === "S") out.poseeCurso = true;
  return out;
}

/** Valor de la sanción según la tarifa de la infracción (sin intereses ni descuentos), tal como lo informa SIMIT. */
export function valorInfraccion(multa: Multa): number | null {
  const values = (multa.infracciones ?? []).map(item => item.valorInfraccion).filter((value): value is number => typeof value === "number" && value > 0);
  return values.length ? values.reduce((sum, value) => sum + value, 0) : null;
}

/** Dígito de verificación de un NIT colombiano. */
export function digitoVerificacion(nit: string): number {
  const weights = [3, 7, 13, 17, 19, 23, 29, 37, 41, 43, 47, 53, 59, 67, 71];
  const sum = [...nit].reverse().reduce((total, digit, index) => total + Number(digit) * weights[index], 0) % 11;
  return sum > 1 ? 11 - sum : sum;
}

/**
 * Estado de cuenta de una empresa por su NIT: todas las multas pendientes a su nombre, en cualquier placa.
 * La misma empresa puede figurar con el NIT de 9 dígitos y con el de 10 (con dígito de verificación), sin
 * repetirse entre ambos: se consultan los dos y se unen. Solo para personas jurídicas.
 */
export async function consultarNit(nit: string): Promise<EstadoCuenta> {
  if (!/^[0-9]{6,12}$/.test(nit)) throw new SimitError("NIT inválido");
  const merged = new Map<string, Multa>();
  const cursos = new Map<string, Curso>();
  const hashes: string[] = [];
  for (const documento of [nit, `${nit}${digitoVerificacion(nit)}`]) {
    const solution = solve(await challenge(), Math.floor(Date.now() / 1000));
    const response = await fetch(QUERY_URL.replace(/consulta$/, "consultaPorInfractor"), {
      method: "POST",
      headers: { ...HEADERS, "Content-Type": "application/json", Accept: "application/json" },
      body: JSON.stringify({ placa: null, idTipoDocumento: 4, numeroDocumento: documento, reCaptchaDTO: { response: JSON.stringify([solution]), consumidor: "1" } }),
      signal: AbortSignal.timeout(180_000),
    });
    const text = await response.text();
    if (!response.ok) throw new SimitError(`la consulta por NIT respondió ${response.status}`);
    let body: { multas?: unknown; cursos?: unknown };
    try {
      body = JSON.parse(text);
    } catch {
      throw new SimitError("la consulta por NIT no devolvió JSON");
    }
    if (!Array.isArray(body.multas)) throw new SimitError("la respuesta por NIT no tiene la forma esperada");
    for (const multa of body.multas as Multa[]) {
      const numero = String(multa.numeroComparendo ?? "").trim().toUpperCase();
      if (numero) merged.set(numero, multa);
    }
    for (const item of Array.isArray(body.cursos) ? (body.cursos as Record<string, unknown>[]) : []) {
      const numero = String(item.numeroMulta ?? "").trim().toUpperCase();
      const curso = String(item.numeroCurso ?? item.certificado ?? "").trim().slice(0, 40);
      // Solo números completos: uno recortado no identifica un comparendo.
      if (!/^\d{20}$/.test(numero) || !curso) continue;
      const fecha = /^(\d{2})\/(\d{2})\/(\d{4})/.exec(String(item.fechaCurso ?? ""));
      const texto = (value: unknown) => (typeof value === "string" && value.trim() ? value.trim().slice(0, 80) : null);
      cursos.set(`${numero}|${curso}`, { numero, curso, fecha: fecha ? `${fecha[3]}-${fecha[2]}-${fecha[1]}` : null, estado: texto(item.estado), ciudad: texto(item.ciudadRealizacion), centro: texto(item.centroInstruccion) });
    }
    hashes.push(createHash("sha256").update(text).digest("hex"));
    await new Promise(resolve => setTimeout(resolve, 3000));
  }
  return { multas: [...merged.values()], huella: createHash("sha256").update(hashes.join("")).digest("hex"), cursos: [...cursos.values()] };
}
