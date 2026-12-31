/**
 * Sesión de la empresa en la sede electrónica. El ingreso pide usuario, clave y los caracteres de una imagen: lo
 * hace una persona de la empresa. La plataforma abre la pantalla de ingreso, le muestra la imagen, envía lo que
 * esa persona escribe y se queda solo con el permiso temporal de la sesión, en memoria. La clave no se guarda.
 */
import type { Browser, Page } from "playwright-core";

const PORTAL = process.env.SEDE_PORTAL ?? "https://ciudadano.runt.gov.co/";
const ESPERA_INGRESO = 5 * 60_000, TOPE_ABIERTAS = 3;
type Captura = { token: string; segundos: number };
type Abierta = { browser: Browser; page: Page; captura: Promise<Captura>; cierre: NodeJS.Timeout };
export type SesionSede = { token: string; hasta: number; usuario: string };

const abiertas = new Map<string, Abierta>();
const sesiones = new Map<string, SesionSede>();
export class IngresoError extends Error { constructor(message: string) { super(message); this.name = "IngresoError"; } }

/** La sesión vigente de esa persona en esa empresa, o null. Se da por vencida un minuto antes. */
export function sesionDe(clave: string): SesionSede | null {
  const s = sesiones.get(clave);
  if (s && s.hasta - 60_000 > Date.now()) return s;
  sesiones.delete(clave);
  return null;
}
export const guardarSesion = (clave: string, sesion: SesionSede) => { sesiones.set(clave, sesion); };
export const olvidarSesion = (clave: string) => { sesiones.delete(clave); };

const abriendo = new Map<string, Promise<{ captcha: string }>>();
/** Cierra el ingreso de esa persona; si todavía se está abriendo, espera a que termine para cerrarlo. */
async function cerrar(clave: string) {
  await abriendo.get(clave)?.catch(() => undefined);
  await cerrarAbierta(clave);
}
async function cerrarAbierta(clave: string) {
  const abierta = abiertas.get(clave);
  if (!abierta) return;
  abiertas.delete(clave);
  clearTimeout(abierta.cierre);
  await abierta.browser.close().catch(() => undefined);
}
/** La imagen de verificación llega un momento después que el formulario: se espera a que esté cargada. */
const imagen = (page: Page) => page.waitForFunction(() => { const src = document.querySelector("#captchaControlChallengeCode-img")?.getAttribute("src") ?? ""; return src.startsWith("data:image/") ? src : false; }, undefined, { timeout: 30_000 })
  .then(handle => handle.jsonValue() as Promise<string>).catch(() => { throw new IngresoError("No fue posible preparar el ingreso. Inténtalo de nuevo."); });

/** Abre la pantalla de ingreso y devuelve la imagen de verificación para mostrársela a la persona. */
export function abrirIngreso(clave: string): Promise<{ captcha: string }> {
  // Un solo ingreso por persona: si ya se está abriendo uno, se espera ese en vez de lanzar otro navegador.
  const enCurso = abriendo.get(clave);
  if (enCurso) return enCurso;
  const promesa = abrir(clave).finally(() => abriendo.delete(clave));
  abriendo.set(clave, promesa);
  return promesa;
}
async function abrir(clave: string): Promise<{ captcha: string }> {
  await cerrarAbierta(clave);
  if (abiertas.size >= TOPE_ABIERTAS) throw new IngresoError("Hay otros ingresos en curso. Inténtalo de nuevo en un par de minutos.");
  let browser: Browser;
  try {
    const { chromium } = await import("playwright-core");
    browser = await chromium.launch({ headless: true, executablePath: process.env.SEDE_CHROMIUM || undefined, args: ["--disable-dev-shm-usage"] });
  } catch { throw new IngresoError("La radicación no está disponible en este momento."); }
  try {
    const page = await (await browser.newContext({ locale: "es-CO", viewport: { width: 1280, height: 900 } })).newPage();
    const captura = new Promise<Captura>(resolve => {
      page.on("response", response => {
        if (!/\/oauth2\/v2\.0\/token/.test(response.url()) || response.request().method() !== "POST") return;
        void response.json().then((body: { access_token?: unknown; expires_in?: unknown }) => { if (typeof body.access_token === "string" && body.access_token) resolve({ token: body.access_token, segundos: Number(body.expires_in) || 3000 }); }).catch(() => undefined);
      });
    });
    await page.goto(PORTAL, { timeout: 60_000 });
    // Aviso de privacidad y pantalla de bienvenida: los mismos dos pasos que da cualquier visitante.
    await page.locator("#continue").click({ timeout: 40_000 });
    await page.waitForSelector("#register", { timeout: 40_000 });
    await page.locator("#continue").click();
    await page.waitForSelector("#signInName", { timeout: 40_000 });
    const captcha = await imagen(page);
    abiertas.set(clave, { browser, page, captura, cierre: setTimeout(() => void cerrar(clave), ESPERA_INGRESO) });
    return { captcha };
  } catch (error) {
    await browser.close().catch(() => undefined);
    throw error instanceof IngresoError ? error : new IngresoError("No fue posible preparar el ingreso. Inténtalo de nuevo.");
  }
}

/** Pide otra imagen de verificación en el ingreso que está abierto. */
export async function otraImagen(clave: string): Promise<{ captcha: string }> {
  const abierta = abiertas.get(clave);
  if (!abierta) return abrirIngreso(clave);
  const previa = await imagen(abierta.page);
  await abierta.page.locator("#captchaControlChallengeCode-generateCaptchaBtn").click();
  await abierta.page.waitForFunction(old => document.querySelector("#captchaControlChallengeCode-img")?.getAttribute("src") !== old, previa, { timeout: 20_000 }).catch(() => undefined);
  return { captcha: await imagen(abierta.page) };
}

/** Envía lo que escribió la persona. Si la sede lo rechaza, devuelve su mensaje y una imagen nueva. */
export async function ingresar(clave: string, datos: { usuario: string; clave: string; captcha: string }): Promise<{ ok: true; sesion: SesionSede } | { ok: false; error: string; captcha: string | null }> {
  const abierta = abiertas.get(clave);
  if (!abierta) return { ok: false, error: "El ingreso venció. Se abrió uno nuevo: escribe otra vez los caracteres de la imagen.", captcha: (await abrirIngreso(clave)).captcha };
  const { page } = abierta;
  await page.fill("#signInName", datos.usuario);
  await page.fill("#password", datos.clave);
  await page.fill("#captchaControlChallengeCode", datos.captcha);
  await page.locator("#next").click();
  const rechazo = page.waitForFunction(() => { const visible = [...document.querySelectorAll(".error.pageLevel, .error.itemLevel")].find(node => (node as HTMLElement).offsetParent !== null && (node.textContent ?? "").trim().length > 3); return visible ? (visible.textContent ?? "").trim() : false; }, undefined, { timeout: 60_000 }).then(handle => handle.jsonValue() as Promise<string>);
  const resultado = await Promise.race([abierta.captura.then(captura => ({ captura })), rechazo.then(error => ({ error })).catch(() => ({ error: "" })), new Promise<{ error: string }>(resolve => setTimeout(() => resolve({ error: "" }), 70_000))]);
  if ("captura" in resultado) {
    const sesion = { token: resultado.captura.token, hasta: Date.now() + resultado.captura.segundos * 1000, usuario: datos.usuario };
    sesiones.set(clave, sesion);
    await cerrar(clave);
    return { ok: true, sesion };
  }
  const texto = resultado.error.replace(/\s+/g, " ").slice(0, 300);
  const captcha = await otraImagen(clave).then(value => value.captcha).catch(() => null);
  // La clave se borra del formulario: no queda escrita en la página abierta.
  await page.fill("#password", "").catch(() => undefined);
  return { ok: false, error: texto || "No se pudo activar la radicación. Revisa la contraseña y el código de seguridad.", captcha };
}
export const cerrarIngreso = cerrar;

/** Rechazos de la sede que hablan de la cuenta (no del código de la imagen): no se reintentan, para no bloquearla. */
const DE_LA_CUENTA = /contrase|usuario|bloque|inactiv|suspend|no existe/i;
const DEL_CODIGO = /c[oó]digo|captcha|imagen|caracteres|verificaci/i;
export const esErrorDeCuenta = (texto: string) => DE_LA_CUENTA.test(texto) && !DEL_CODIGO.test(texto);
const CIRILICAS: Record<string, string> = { "а": "a", "в": "B", "е": "e", "к": "k", "м": "M", "н": "H", "о": "o", "р": "p", "с": "c", "т": "T", "у": "y", "х": "x", "А": "A", "В": "B", "Е": "E", "К": "K", "М": "M", "Н": "H", "О": "O", "Р": "P", "С": "C", "Т": "T", "У": "Y", "Х": "X" };
/** La lectura del código a letras y números ASCII: cirílicas parecidas a su par latino, sin tildes, sin espacios ni signos. */
export const normalizarCodigo = (lectura: string) => [...lectura].map(letra => CIRILICAS[letra] ?? letra).join("").normalize("NFD").replace(/[̀-ͯ]/g, "").replace(/[^A-Za-z0-9]/g, "").slice(0, 12);
type Pasos = { abrirIngreso: typeof abrirIngreso; otraImagen: typeof otraImagen; ingresar: typeof ingresar; cerrarIngreso: typeof cerrar };

/**
 * Ingreso del sistema con la credencial que guardó la empresa: lee el código de la imagen con `resolver` y lo intenta
 * hasta `intentos` veces si la sede rechaza el código. Si la sede rechaza la cuenta, se detiene en el primer intento.
 */
export async function ingresarSolo(clave: string, cuenta: { usuario: string; clave: string }, resolver: (imagen: string) => Promise<string>, intentos = 3,
  pasos: Pasos = { abrirIngreso, otraImagen, ingresar, cerrarIngreso: cerrar }): Promise<SesionSede> {
  let captcha: string | null = (await pasos.abrirIngreso(clave)).captcha;
  let ultimo = "";
  for (let intento = 0; intento < intentos && captcha; intento += 1) {
    const letras = normalizarCodigo(await resolver(captcha).catch(() => ""));
    if (letras.length < 3) { captcha = (await pasos.otraImagen(clave).catch(() => ({ captcha: null }))).captcha; continue; }
    const r = await pasos.ingresar(clave, { usuario: cuenta.usuario, clave: cuenta.clave, captcha: letras });
    if (r.ok) return r.sesion;
    ultimo = r.error;
    if (esErrorDeCuenta(r.error)) break;
    captcha = r.captcha;
  }
  await pasos.cerrarIngreso(clave).catch(() => undefined);
  throw new IngresoError(ultimo && esErrorDeCuenta(ultimo) ? ultimo : "No fue posible entrar a la sede con la cuenta guardada. Se intentará de nuevo más tarde.");
}
