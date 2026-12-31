/**
 * Datos abiertos de la Federación Colombiana de Municipios: «Historial de multas reportadas en el SIMIT»
 * (datos.gov.co, conjunto 72nf-y4v3). Trae, por placa y fecha de la multa, su valor y si fue pagada.
 * No trae el número del comparendo: el cruce se hace por placa y día de la infracción.
 */
const BASE = "https://www.datos.gov.co";
const DATASET = "72nf-y4v3";

export type Multa = { placa: string; fecha_multa: string; valor_multa?: string; ciudad?: string; pagado_si_no?: string };

export async function fechaDeCorte(): Promise<Date> {
  const response = await fetch(`${BASE}/api/views/${DATASET}.json`, { signal: AbortSignal.timeout(30_000) });
  const body = (await response.json()) as { rowsUpdatedAt?: number };
  if (!response.ok || typeof body.rowsUpdatedAt !== "number") throw new Error(`datos abiertos respondió ${response.status}`);
  return new Date(body.rowsUpdatedAt * 1000);
}

export async function multasDe(placas: string[]): Promise<Multa[]> {
  const safe = placas.filter(placa => /^[A-Z0-9]{4,8}$/.test(placa));
  if (safe.length === 0) return [];
  const where = `placa in(${safe.map(placa => `'${placa}'`).join(",")})`;
  const response = await fetch(`${BASE}/resource/${DATASET}.json?$where=${encodeURIComponent(where)}&$limit=50000`, { signal: AbortSignal.timeout(60_000) });
  const body = (await response.json()) as unknown;
  if (!response.ok || !Array.isArray(body)) throw new Error(`datos abiertos respondió ${response.status}`);
  return body as Multa[];
}

const bogotaDay = new Intl.DateTimeFormat("es-CO", { day: "2-digit", month: "2-digit", year: "numeric", timeZone: "America/Bogota" });

/**
 * Busca la multa de un comparendo: misma placa y mismo día de la infracción.
 * Si ese día hay varias multas de la placa y no coinciden entre sí en «pagado», no se decide nada.
 */
export function cruzar(multas: Multa[], placa: string, fechaInfraccion: Date): { pagado: "SI" | "NO"; valor: number | null } | null {
  const day = bogotaDay.format(fechaInfraccion);
  const same = multas.filter(multa => multa.placa === placa && multa.fecha_multa === day && (multa.pagado_si_no === "SI" || multa.pagado_si_no === "NO"));
  if (same.length === 0) return null;
  const answers = new Set(same.map(multa => multa.pagado_si_no));
  if (answers.size !== 1) return null;
  const valor = Number(same[0].valor_multa);
  return { pagado: same[0].pagado_si_no as "SI" | "NO", valor: Number.isFinite(valor) && valor > 0 ? valor : null };
}
