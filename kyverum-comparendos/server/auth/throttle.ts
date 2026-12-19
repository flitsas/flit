/** Cuenta de intentos en memoria, por clave, dentro de una ventana de tiempo. */
const DEFAULT_WINDOW_MS = 15 * 60 * 1000;
const MAX_TRACKED = 100_000;

type Entry = { count: number; resetAt: number };
const attempts = new Map<string, Entry>();

function sweep(now: number) {
  for (const [key, entry] of attempts) if (entry.resetAt <= now) attempts.delete(key);
}

/**
 * Anota un intento y dice si quedó dentro del límite.
 * Se cuenta ANTES de hacer el trabajo: así una ráfaga de peticiones simultáneas no pasa entera.
 * Quien combine varios contadores debe encadenarlos con && y poner primero el de la dirección: así una
 * dirección que ya superó su tope deja de sumar a los contadores de otras personas y de crear claves nuevas.
 * Si no queda espacio para llevar la cuenta de una clave nueva, el intento se rechaza.
 */
export function attempt(key: string, limit: number, now = Date.now(), windowMs = DEFAULT_WINDOW_MS): boolean {
  const entry = attempts.get(key);
  if (entry && entry.resetAt > now) {
    entry.count += 1;
    return entry.count <= limit;
  }
  if (attempts.size >= MAX_TRACKED) sweep(now);
  if (attempts.size >= MAX_TRACKED) return false;
  attempts.set(key, { count: 1, resetAt: now + windowMs });
  return limit >= 1;
}

/** Devuelve un intento: un acierto no debe gastar el cupo compartido de una oficina o de un correo. */
export function forgive(key: string): void {
  const entry = attempts.get(key);
  if (entry) entry.count = Math.max(0, entry.count - 1);
}

export function clearAttempts(key: string): void {
  attempts.delete(key);
}

export function resetThrottle(): void {
  attempts.clear();
}

/** Solo para pruebas: cuántas claves hay anotadas. */
export function throttleSizeForTests(): number {
  return attempts.size;
}

/** Solo para pruebas: llena el registro hasta su tope. */
export function fillThrottleForTests(now = Date.now()): void {
  for (let i = attempts.size; i < MAX_TRACKED; i += 1) attempts.set(`relleno:${i}`, { count: 1, resetAt: now + DEFAULT_WINDOW_MS });
}
