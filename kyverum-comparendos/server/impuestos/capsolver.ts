/**
 * Cliente mínimo de CapSolver para resolver captchas de los portales de impuesto. Portado del patrón de kyverum-verify
 * (`cloudflare.ts`): solo expone códigos con forma ERROR_*, nunca texto libre del proveedor, y acota los tiempos. La
 * clave vive en `CAPSOLVER_KEY` (copiada de servidor a servidor, nunca en el repo). Sin clave, el modo live no corre.
 */
const API = "https://api.capsolver.com";
const TIMEOUT_MS = 25_000;
const MAX_POLL = 40;

export const capsolverConfigurado = () => Boolean(process.env.CAPSOLVER_KEY);

function codigo(code: unknown): string {
  return typeof code === "string" && /^ERROR_[A-Z_]+$/.test(code) ? ` (${code})` : "";
}

async function post(path: string, body: unknown): Promise<Record<string, unknown>> {
  const res = await fetch(`${API}${path}`, { method: "POST", headers: { "content-type": "application/json" }, body: JSON.stringify(body), signal: AbortSignal.timeout(TIMEOUT_MS) });
  const data = (await res.json()) as Record<string, unknown>;
  if (!res.ok) throw new Error(`CapSolver HTTP ${res.status}${codigo((data as { errorCode?: string }).errorCode)}`);
  return data;
}

const sleep = (ms: number) => new Promise(resolve => setTimeout(resolve, ms));

/** Crea la tarea, espera el resultado y devuelve la solución. `extraer` saca el token del tipo de tarea. */
async function resolver<T>(task: Record<string, unknown>, extraer: (solution: Record<string, unknown>) => T | undefined): Promise<T> {
  const key = process.env.CAPSOLVER_KEY;
  if (!key) throw new Error("CAPSOLVER_KEY no configurada: no se puede resolver el captcha en modo live");
  const creada = await post("/createTask", { clientKey: key, task });
  if (creada.errorId || typeof creada.taskId !== "string") throw new Error(`CapSolver no creó la tarea${codigo(creada.errorCode)}`);
  for (let i = 0; i < MAX_POLL; i += 1) {
    await sleep(3_000);
    const res = await post("/getTaskResult", { clientKey: key, taskId: creada.taskId });
    if (res.errorId || res.status === "failed") throw new Error(`CapSolver no resolvió el captcha${codigo(res.errorCode)}`);
    if (res.status === "ready") {
      const valor = extraer((res.solution ?? {}) as Record<string, unknown>);
      if (valor !== undefined) return valor;
      throw new Error("CapSolver entregó una solución sin el token esperado");
    }
  }
  throw new Error("CapSolver agotó el tiempo de espera del captcha");
}

/** reCAPTCHA v2 de casilla (p. ej. Bogotá). Devuelve el `g-recaptcha-response`. */
export function resolverRecaptchaV2(websiteURL: string, websiteKey: string): Promise<string> {
  return resolver({ type: "ReCaptchaV2TaskProxyLess", websiteURL, websiteKey }, s => (typeof s.gRecaptchaResponse === "string" ? s.gRecaptchaResponse : undefined));
}

/** Cloudflare Turnstile (p. ej. los portales Quipux y Datasoft). Devuelve el token. */
export function resolverTurnstile(websiteURL: string, websiteKey: string): Promise<string> {
  return resolver({ type: "AntiTurnstileTaskProxyLess", websiteURL, websiteKey }, s => (typeof s.token === "string" ? s.token : undefined));
}

/**
 * Código de una imagen (letras y números). `imagen` es el data URL o el base64 de la imagen. Lo usa el ingreso
 * automático de la empresa a la sede electrónica, con la credencial que la propia empresa guardó.
 */
export function resolverImagen(imagen: string): Promise<string> {
  const body = imagen.replace(/^data:image\/[a-z+]+;base64,/i, "");
  return resolver({ type: "ImageToTextTask", body }, s => (typeof s.text === "string" && s.text.trim() ? s.text.trim() : undefined));
}
