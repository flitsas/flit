import { expect, type Locator, type Page, type Request, type TestInfo } from "playwright/test";
import { mkdirSync, readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { CARPETA_CAPTURAS } from "./entorno";

/** Con `zona` captura ese bloque completo, aunque no quepa en la ventana. */
export async function capturar(page: Page, info: TestInfo, paso: string, zona?: Locator) {
  const dir = join(CARPETA_CAPTURAS, info.titlePath[0].replace(/\W+/g, "-"), info.title.replace(/[^\w.-]+/g, "_").slice(0, 80));
  mkdirSync(dir, { recursive: true });
  const path = join(dir, `${paso.replace(/[^\w.-]+/g, "_")}.png`);
  const ventana = page.viewportSize();
  if (!zona || !ventana) return void (await page.screenshot({ path }));
  await page.setViewportSize({ width: ventana.width, height: 3200 });
  await zona.screenshot({ path });
  await page.setViewportSize(ventana);
}

export async function sinDesborde(page: Page) {
  const r = await page.evaluate(() => ({ ancho: document.documentElement.scrollWidth, ventana: window.innerWidth }));
  expect.soft(r.ancho, `la página desborda a ${r.ventana}px`).toBeLessThanOrEqual(r.ventana + 1);
}

/** Pega con el portapapeles real del navegador, como al copiar de Excel. */
export async function pegar(page: Page, campo: Locator, texto: string) {
  await page.context().grantPermissions(["clipboard-read", "clipboard-write"]);
  await campo.click();
  await campo.press("ControlOrMeta+a");
  await page.evaluate((t) => navigator.clipboard.writeText(t), texto);
  await page.keyboard.press("ControlOrMeta+v");
}

/** Reemplaza el valor a mano: `fill` escribe mientras el campo de pesos cambia de formato al enfocarse y el resultado depende del tiempo. */
export async function escribir(campo: Locator, texto: string) {
  await campo.click();
  await campo.press("ControlOrMeta+a");
  await campo.pressSequentially(texto);
}

/** Ejecuta una acción y devuelve la petición que envía y su respuesta. */
export async function conPeticion(page: Page, metodo: string, ruta: RegExp, accion: () => Promise<unknown>) {
  const espera = page.waitForResponse((r) => r.request().method() === metodo && ruta.test(r.url()));
  await accion();
  const r = await espera;
  const texto = await r.text().catch(() => "");
  const enviado = (() => {
    try {
      return r.request().postDataJSON();
    } catch {
      return null;
    }
  })();
  return { status: r.status(), enviado, recibido: texto ? JSON.parse(texto) : null };
}

/** Cuenta las escrituras que salen mientras dura la acción. */
export async function escrituras(page: Page, accion: () => Promise<unknown>, ruta = "/api/v1/admin/") {
  const vistas: string[] = [];
  const anotar = (r: Request) => ["POST", "PUT", "PATCH", "DELETE"].includes(r.method()) && r.url().includes(ruta) && vistas.push(`${r.method()} ${new URL(r.url()).pathname}`);
  page.on("request", anotar);
  await accion();
  await page.waitForTimeout(500);
  page.off("request", anotar);
  return vistas;
}

const PNPM = resolve(__dirname, "../../node_modules/.pnpm");
let fuenteAxe: string | undefined;

/** Violaciones de axe (WCAG 2.1 AA) de la pantalla: `regla: objetivo`. Excluye solo el pie general de la aplicación, ajeno a esta épica. */
export async function axe(page: Page, alcance = "main") {
  fuenteAxe ??= readFileSync(join(PNPM, readdirSync(PNPM).find((d) => d.startsWith("axe-core@"))!, "node_modules/axe-core/axe.min.js"), "utf8");
  await page.waitForTimeout(400); // transiciones de entrada: a media opacidad el contraste da falsos positivos
  await page.evaluate(fuenteAxe);
  return page.evaluate(async (sel) => {
    const motor = (window as unknown as { axe: { run: (c: unknown, o: unknown) => Promise<{ violations: { id: string; nodes: { target: string[]; failureSummary?: string }[] }[] }> } }).axe;
    const pie = [...document.querySelectorAll("footer.border-t")].filter((f) => !f.closest('[role="dialog"]'));
    const r = await motor.run({ include: [document.querySelector(sel) ?? document.documentElement], exclude: pie }, { runOnly: ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"] });
    return r.violations.flatMap((v) => v.nodes.slice(0, 3).map((n) => `${v.id}: ${n.target.join(" ")} :: ${(n.failureSummary ?? "").replace(/\s+/g, " ").slice(0, 220)}`));
  }, alcance);
}

/** Elige una opción de un SearchableSelect. */
export async function elegir(campo: Locator, texto: string | RegExp) {
  await campo.click();
  if (typeof texto === "string") await campo.fill(texto);
  const lista = campo.page().getByRole("option", { name: texto });
  await lista.first().click();
}

/** Anchos de los bloques de la cotización, en claro y oscuro. */
export const VISTAS_TRAMITE = [
  { nombre: "375", ancho: 375, alto: 667 },
  { nombre: "768", ancho: 768, alto: 1024 },
  { nombre: "1023", ancho: 1023, alto: 768 },
  { nombre: "1024", ancho: 1024, alto: 768 },
  { nombre: "1440", ancho: 1440, alto: 900 },
  { nombre: "zoom-200", ancho: 720, alto: 450 }, // 1440x900 al 200 %
  { nombre: "1440-oscuro", ancho: 1440, alto: 900, oscuro: true },
  { nombre: "375-oscuro", ancho: 375, alto: 667, oscuro: true },
];

/** Partes del bloque que se salen de él sin estar en una caja con desplazamiento propio. */
export const salidos = (p: Page, selector: string) =>
  p.evaluate((sel) => {
    const zona = document.querySelector(sel)!;
    const borde = zona.getBoundingClientRect().right + 1;
    return [...zona.querySelectorAll<HTMLElement>("*")].filter((e) => {
      const r = e.getBoundingClientRect();
      const caja = e.parentElement?.closest('[role="region"][tabindex="0"]');
      return r.width > 1 && r.right > borde && !(caja && zona.contains(caja));
    }).map((e) => `${e.tagName} ${(e.textContent ?? "").trim().slice(0, 50)} ${Math.round(e.getBoundingClientRect().right - borde)}px`).slice(0, 5);
  }, selector);
