import { randomBytes, scrypt, timingSafeEqual } from "node:crypto";

// scrypt con sal por contraseña. El formato guarda los parámetros para poder subirlos más adelante.
const N = 32768;
const R = 8;
const P = 1;
const KEY_LENGTH = 64;
const MAX_MEMORY = 128 * N * R * 2;

function derive(password: string, salt: Buffer, n: number, r: number, p: number): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    scrypt(password.normalize("NFKC"), salt, KEY_LENGTH, { N: n, r, p, maxmem: MAX_MEMORY }, (error, key) => (error ? reject(error) : resolve(key)));
  });
}

export async function hashPassword(password: string): Promise<string> {
  const salt = randomBytes(16);
  const key = await derive(password, salt, N, R, P);
  return `scrypt$${N}$${R}$${P}$${salt.toString("base64")}$${key.toString("base64")}`;
}

export async function verifyPassword(password: string, stored: string | null | undefined): Promise<boolean> {
  const parts = (stored ?? "").split("$");
  if (parts.length !== 6 || parts[0] !== "scrypt") return false;
  const [n, r, p] = parts.slice(1, 4).map(Number);
  if (![n, r, p].every(Number.isInteger) || n > N * 4 || r > 16 || p > 4) return false;
  try {
    const expected = Buffer.from(parts[5], "base64");
    const actual = await derive(password, Buffer.from(parts[4], "base64"), n, r, p);
    return expected.length === actual.length && timingSafeEqual(expected, actual);
  } catch {
    return false;
  }
}

// Se compara contra esta huella cuando la cuenta no existe: el tiempo de respuesta no revela qué correos están registrados.
let decoy: Promise<string> | null = null;
export function verifyAgainstDecoy(password: string): Promise<boolean> {
  decoy ??= hashPassword(randomBytes(24).toString("base64"));
  return decoy.then(hash => verifyPassword(password, hash)).then(() => false);
}

/** Contraseña temporal de 14 caracteres, sin los que se confunden al copiarlos (0 y O, 1, l e I), siempre con letra y número. */
export function temporaryPassword(): string {
  const skip = new Set(["0", "O", "o", "1", "l", "I", "i"]);
  const all: string[] = [];
  for (let code = 48; code <= 122; code += 1) {
    const char = String.fromCharCode(code);
    if (/[0-9A-Za-z]/.test(char) && !skip.has(char)) all.push(char);
  }
  for (;;) {
    const value = Array.from(randomBytes(14), byte => all[byte % all.length]).join("");
    if (/[A-Za-z]/.test(value) && /\d/.test(value)) return value;
  }
}

export const PASSWORD_RULES ="Mínimo 10 caracteres, con al menos una letra y un número.";

export function passwordProblem(password: string): string | null {
  if (password.length < 10 || password.trim().length < 10) return "La contraseña debe tener al menos 10 caracteres, sin contar espacios al inicio o al final.";
  if (password.length > 128) return "La contraseña no puede superar los 128 caracteres.";
  if (!/\p{L}/u.test(password) || !/\d/.test(password)) return "La contraseña debe incluir al menos una letra y un número.";
  return null;
}
