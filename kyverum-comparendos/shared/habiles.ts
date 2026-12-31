/**
 * Días hábiles en Colombia: de lunes a viernes, sin los festivos nacionales. Los festivos se calculan por regla
 * (fijos, trasladados al lunes y los que dependen de la Pascua), así no hay que mantener una lista por año.
 * Las fechas se manejan como texto AAAA-MM-DD para no depender de la zona horaria.
 */
const iso = (date: Date) => date.toISOString().slice(0, 10);
const utc = (year: number, month: number, day: number) => new Date(Date.UTC(year, month - 1, day));
const mas = (date: Date, days: number) => new Date(date.getTime() + days * 86_400_000);
/** Si no cae en lunes, pasa al lunes siguiente. */
const alLunes = (date: Date) => mas(date, (8 - date.getUTCDay()) % 7);

/** Domingo de Pascua (algoritmo gregoriano anónimo). */
function pascua(year: number): Date {
  const a = year % 19, b = Math.floor(year / 100), c = year % 100, d = Math.floor(b / 4), e = b % 4;
  const f = Math.floor((b + 8) / 25), g = Math.floor((b - f + 1) / 3), h = (19 * a + b - d - g + 15) % 30;
  const i = Math.floor(c / 4), k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = Math.floor((a + 11 * h + 22 * l) / 451);
  const month = Math.floor((h + l - 7 * m + 114) / 31), day = ((h + l - 7 * m + 114) % 31) + 1;
  return utc(year, month, day);
}

const cache = new Map<number, Set<string>>();
/** Festivos nacionales de un año. */
export function festivos(year: number): Set<string> {
  const known = cache.get(year);
  if (known) return known;
  const p = pascua(year);
  const dias = [
    // Fijos
    utc(year, 1, 1), utc(year, 5, 1), utc(year, 7, 20), utc(year, 8, 7), utc(year, 12, 8), utc(year, 12, 25),
    // Trasladados al lunes
    ...[[1, 6], [3, 19], [6, 29], [8, 15], [10, 12], [11, 1], [11, 11]].map(([month, day]) => alLunes(utc(year, month, day))),
    // Semana Santa
    mas(p, -3), mas(p, -2),
    // Ascensión, Corpus Christi y Sagrado Corazón, trasladados al lunes
    alLunes(mas(p, 39)), alLunes(mas(p, 60)), alLunes(mas(p, 68)),
  ];
  const set = new Set(dias.map(iso));
  cache.set(year, set);
  return set;
}

export function esHabil(dia: string): boolean {
  const date = new Date(`${dia}T00:00:00Z`);
  const weekday = date.getUTCDay();
  return weekday !== 0 && weekday !== 6 && !festivos(date.getUTCFullYear()).has(dia);
}

/** El día en que se cumplen `dias` hábiles contados desde el día siguiente a `desde`. */
export function sumarHabiles(desde: string, dias: number): string {
  let date = new Date(`${desde}T00:00:00Z`);
  let left = dias;
  while (left > 0) {
    date = mas(date, 1);
    if (esHabil(iso(date))) left -= 1;
  }
  return iso(date);
}

/** Días hábiles que hay después de `desde` hasta `hasta`, inclusive. Negativo si `hasta` es anterior. */
export function habilesEntre(desde: string, hasta: string): number {
  if (hasta === desde) return 0;
  const sign = hasta > desde ? 1 : -1;
  const [from, to] = sign === 1 ? [desde, hasta] : [hasta, desde];
  let date = new Date(`${from}T00:00:00Z`);
  const end = new Date(`${to}T00:00:00Z`).getTime();
  let count = 0;
  while (date.getTime() < end) {
    date = mas(date, 1);
    if (esHabil(iso(date))) count += 1;
  }
  return sign * count;
}

/** Término para resolver una petición: quince días siguientes a su recepción (Ley 1437 de 2011, artículo 14). */
export const TERMINO_PETICION = 15;

/**
 * Si corresponde insistir en un derecho de petición sin respuesta: el término venció y, si ya se insistió, el término
 * que corre desde la última insistencia también venció. Fechas en AAAA-MM-DD de Bogotá.
 */
export function correspondeInsistir(enviado: string, ultimaInsistencia: string | null, hoy: string): boolean {
  if (hoy <= sumarHabiles(enviado, TERMINO_PETICION)) return false;
  return !ultimaInsistencia || hoy > sumarHabiles(ultimaInsistencia, TERMINO_PETICION);
}
