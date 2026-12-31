/**
 * Cifrado en reposo de datos personales (Ley 1581/2012, principio de seguridad). Solo se cifra lo imprescindible para
 * la finalidad declarada (documento y nombre del tenedor, para liquidar el impuesto de la flota del banco). La clave
 * vive en `PII_KEY` (32 bytes en base64, generada en el servidor y nunca en el repo). AES-256-GCM con IV y tag por
 * registro: se descifra solo en el momento de usar el dato, nunca se guarda ni se registra en texto plano.
 */
import crypto from "node:crypto";

const IV_BYTES = 12;
const TAG_BYTES = 16;

export const cifradoConfigurado = () => Boolean(process.env.PII_KEY);

function clave(): Buffer {
  const raw = process.env.PII_KEY;
  if (!raw) throw new Error("PII_KEY no configurada: no se pueden guardar datos personales cifrados");
  const key = Buffer.from(raw, "base64");
  if (key.length !== 32) throw new Error("PII_KEY debe ser 32 bytes en base64");
  return key;
}

/** Cifra bytes (p. ej. un PDF con datos personales). Devuelve IV || tag || cifrado, para una columna bytea. */
export function cifrarBytes(datos: Buffer): Buffer {
  const iv = crypto.randomBytes(IV_BYTES);
  const cipher = crypto.createCipheriv("aes-256-gcm", clave(), iv);
  const cifrado = Buffer.concat([cipher.update(datos), cipher.final()]);
  return Buffer.concat([iv, cipher.getAuthTag(), cifrado]);
}

/** Cifra un texto. Devuelve IV || tag || cifrado, para guardar en una columna bytea. */
export const cifrar = (texto: string): Buffer => cifrarBytes(Buffer.from(texto, "utf8"));

/** Descifra lo que produjo `cifrar`. `null` si el valor es nulo. */
export function descifrar(valor: Buffer | null | undefined): string | null {
  return descifrarBytes(valor)?.toString("utf8") ?? null;
}

/** Descifra lo que produjo `cifrarBytes`. `null` si el valor es nulo o demasiado corto. */
export function descifrarBytes(valor: Buffer | null | undefined): Buffer | null {
  if (!valor || valor.length < IV_BYTES + TAG_BYTES) return null;
  const iv = valor.subarray(0, IV_BYTES);
  const tag = valor.subarray(IV_BYTES, IV_BYTES + TAG_BYTES);
  const datos = valor.subarray(IV_BYTES + TAG_BYTES);
  const decipher = crypto.createDecipheriv("aes-256-gcm", clave(), iv);
  decipher.setAuthTag(tag);
  return Buffer.concat([decipher.update(datos), decipher.final()]);
}

/** Documento enmascarado para mostrar sin revelar: deja ver solo los últimos dígitos. */
export function enmascarar(documento: string): string {
  const limpio = documento.replace(/\D/g, "");
  return limpio.length <= 4 ? "····" : `····${limpio.slice(-4)}`;
}
