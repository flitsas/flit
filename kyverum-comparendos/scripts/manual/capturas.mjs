/**
 * Capturas del manual: recorre el sistema en vivo con cada rol y fotografía cada pantalla y los diálogos de los pasos a
 * paso. Corre contra una instancia local con datos de prueba (nunca contra producción) y deja las imágenes en
 * docs/manual/capturas. Lo que no encuentra lo informa al final: una captura que falta es un paso del manual que no
 * coincide con la pantalla.
 *
 * Uso: MANUAL_URL=http://localhost:4144 MANUAL_CLAVE_ARCHIVO=/ruta/clave.txt CHROMIUM=/ruta/chrome \
 *      node scripts/manual/capturas.mjs [nombre-de-captura ...]
 * Cuentas: qa-super, qa-admin1 y qa-usuario1 (@kyverum.com) de la base local de prueba.
 */
import fs from "node:fs";
import path from "node:path";
import { chromium } from "playwright-core";

const BASE = process.env.MANUAL_URL ?? "http://localhost:4144";
if (!/^http:\/\/localhost:\d+$/.test(BASE)) throw new Error("Las capturas se hacen solo contra una instancia local (http://localhost:PUERTO).");
const CLAVE = fs.readFileSync(process.env.MANUAL_CLAVE_ARCHIVO ?? "", "utf8").trim();
const SALIDA = path.resolve(import.meta.dirname, "../../docs/manual/capturas");
const CUENTAS = { super: "qa-super@kyverum.com", admin: "qa-admin1@kyverum.com", usuario: "qa-usuario1@kyverum.com" };
fs.mkdirSync(SALIDA, { recursive: true });

const boton = (page, nombre) => page.getByRole("button", { name: nombre }).first();
const esperar = page => page.waitForLoadState("networkidle").catch(() => undefined).then(() => page.waitForTimeout(600));
const ir = async (page, ruta) => { await page.goto(BASE + ruta); await esperar(page); };
const dialogo = page => page.locator("dialog[open] .modal__card").last();

/**
 * Cada captura: rol, qué hacer y qué fotografiar. `elemento` = solo esa parte (un diálogo, un panel);
 * sin `elemento`, la ventana completa. Los nombres son los que usa el manual para ubicarlas.
 */
const CAPTURAS = [
  { nombre: "ingreso", rol: null, pasos: p => ir(p, "/ingresar") },
  { nombre: "tablero", rol: "admin", pasos: p => ir(p, "/") },
  { nombre: "tablero-para-hoy", rol: "admin", pasos: async p => { await ir(p, "/"); }, elemento: p => p.locator("section", { hasText: "Para hoy" }).first() },
  { nombre: "menu-usuario", rol: "usuario", pasos: async p => { await ir(p, "/"); await boton(p, /Tu cuenta/).click(); await p.waitForTimeout(400); }, recorte: { x: 760, y: 0, width: 680, height: 560 } },
  { nombre: "comparendos", rol: "admin", pasos: p => ir(p, "/comparendos") },
  { nombre: "comparendo-detalle", rol: "admin", pasos: async p => { await ir(p, "/comparendos"); await p.locator("main a[href^='/comparendos/']").first().click(); await esperar(p); } },
  { nombre: "flota", rol: "admin", pasos: p => ir(p, "/flota") },
  { nombre: "flota-agregar", rol: "admin", pasos: async p => { await ir(p, "/flota"); await boton(p, /Agregar vehículos/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "ficha-comparendo", rol: "admin", pasos: async p => { await ir(p, "/flota"); await p.locator("main a[href^='/flota/comparendo/']").first().click(); await esperar(p); } },
  { nombre: "solicitar-pago", rol: "admin", pasos: async p => { await ir(p, "/flota"); await p.locator("main a[href^='/flota/comparendo/']").first().click(); await esperar(p); await boton(p, /Solicitar (el )?pago/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "conductores", rol: "admin", pasos: p => ir(p, "/conductores") },
  { nombre: "conductores-cargar", rol: "admin", pasos: async p => { await ir(p, "/conductores"); await boton(p, /Cargar conductores/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "impuestos", rol: "admin", pasos: p => ir(p, "/impuestos") },
  { nombre: "impuestos-cargar", rol: "admin", pasos: async p => { await ir(p, "/impuestos"); await boton(p, /Cargar estado de cuenta/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "pagos", rol: "admin", pasos: p => ir(p, "/pagos") },
  { nombre: "pagos-registrar", rol: "admin", pasos: async p => { await ir(p, "/pagos"); await boton(p, /Registrar pagos/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "puntos", rol: "admin", pasos: p => ir(p, "/puntos") },
  { nombre: "estadisticas", rol: "admin", pasos: p => ir(p, "/estadisticas") },
  { nombre: "peticiones", rol: "admin", pasos: p => ir(p, "/peticiones") },
  { nombre: "peticiones-firma", rol: "admin", pasos: async p => { await ir(p, "/peticiones"); await boton(p, /Datos de quien firma/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "cambio-de-infractor", rol: "admin", pasos: p => ir(p, "/cambio-de-infractor") },
  { nombre: "recobro", rol: "admin", pasos: p => ir(p, "/recobro") },
  { nombre: "recobro-cargar", rol: "admin", pasos: async p => { await ir(p, "/recobro"); await boton(p, /Cargar contratos/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "recobro-enlace", rol: "admin", pasos: async p => { await ir(p, "/recobro"); await boton(p, /Enlace para el cliente/).click(); await esperar(p); await boton(p, /Crear enlace/).click(); await p.locator("code.enlace__url").waitFor(); }, elemento: dialogo },
  { nombre: "portal-locatario", rol: null, pasos: async p => { const url = await paginaDe("admin").then(a => a.locator("code.enlace__url").textContent()); await p.goto(url.trim().replace(/^https?:\/\/[^/]+/, BASE)); await esperar(p); } },
  { nombre: "aprobaciones", rol: "admin", pasos: p => ir(p, "/aprobaciones") },
  { nombre: "secretarias", rol: "admin", pasos: p => ir(p, "/secretarias") },
  { nombre: "plantilla", rol: "admin", pasos: p => ir(p, "/plantilla") },
  { nombre: "fundamento", rol: "admin", pasos: p => ir(p, "/fundamento") },
  { nombre: "activos", rol: "admin", pasos: p => ir(p, "/activos") },
  { nombre: "activos-indicadores", rol: "admin", pasos: p => ir(p, "/activos"), elemento: p => p.locator("section", { hasText: "Indicadores del mes" }).first() },
  { nombre: "activos-cumplimiento", rol: "admin", pasos: async p => { await ir(p, "/activos"); await boton(p, /^Cumplimiento por contrato$/).click(); await esperar(p); } },
  { nombre: "activos-siniestros", rol: "admin", pasos: async p => { await ir(p, "/activos"); await boton(p, /^Siniestros$/).click(); await esperar(p); } },
  { nombre: "activos-conciliacion", rol: "admin", pasos: async p => { await ir(p, "/activos"); await boton(p, /^Conciliación del inventario$/).click(); await esperar(p); } },
  { nombre: "activos-registrar-siniestro", rol: "admin", pasos: async p => { await ir(p, "/activos"); await boton(p, /^Siniestros$/).click(); await esperar(p); await boton(p, /^Registrar siniestro$/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "ficha-vehiculo", rol: "admin", pasos: async p => { await ir(p, "/activos"); await p.locator("main a[href^='/activos/vehiculo/']").first().click(); await esperar(p); } },
  { nombre: "pesv", rol: "admin", pasos: p => ir(p, "/pesv") },
  { nombre: "pesv-plan", rol: "admin", pasos: async p => { await ir(p, "/pesv"); await boton(p, /^Plan anual$/).click(); await esperar(p); } },
  { nombre: "pesv-indicadores", rol: "admin", pasos: async p => { await ir(p, "/pesv"); await boton(p, /^Indicadores$/).click(); await esperar(p); } },
  { nombre: "pesv-datos", rol: "admin", pasos: async p => { await ir(p, "/pesv"); await boton(p, /^Datos del PESV$/).click(); await esperar(p); }, elemento: dialogo },
  { nombre: "usuarios", rol: "admin", pasos: p => ir(p, "/usuarios") },
  { nombre: "integraciones", rol: "admin", pasos: p => ir(p, "/integraciones") },
  { nombre: "empresas", rol: "super", pasos: p => ir(p, "/empresas") },
  { nombre: "cambiar-clave", rol: "admin", pasos: p => ir(p, "/cambiar-clave") },
];

const browser = await chromium.launch({ headless: true, executablePath: process.env.CHROMIUM || undefined });
const solo = new Set(process.argv.slice(2));
const contextos = new Map();
async function paginaDe(rol) {
  if (contextos.has(rol)) return contextos.get(rol);
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 1.25, locale: "es-CO", reducedMotion: "reduce", colorScheme: "light" });
  const page = await ctx.newPage();
  if (rol) {
    await ir(page, "/ingresar");
    await page.locator("input[type=email]").fill(CUENTAS[rol]);
    await page.locator("input[type=password]").fill(CLAVE);
    await page.getByRole("button", { name: /Ingresar/ }).click();
    await page.waitForURL(u => !u.pathname.startsWith("/ingresar"), { timeout: 15_000 });
  }
  contextos.set(rol, page);
  return page;
}

const faltantes = [];
for (const c of CAPTURAS) {
  if (solo.size && !solo.has(c.nombre)) continue;
  const page = await paginaDe(c.rol);
  try {
    await c.pasos(page);
    await page.evaluate(() => document.fonts.ready);
    const archivo = path.join(SALIDA, `${c.nombre}.jpg`);
    if (c.elemento) await c.elemento(page).screenshot({ path: archivo, type: "jpeg", quality: 75, timeout: 10_000 });
    else await page.screenshot({ path: archivo, type: "jpeg", quality: 75, ...(c.recorte ? { clip: c.recorte } : {}) });
    console.log(`ok ${c.nombre}`);
  } catch (error) {
    faltantes.push(`${c.nombre}: ${(error.message ?? String(error)).split("\n")[0]}`);
  }
  // Un diálogo abierto no debe quedar encima de la captura siguiente.
  if (c.nombre !== "recobro-enlace") await page.keyboard.press("Escape").catch(() => undefined);
}
await browser.close();
if (faltantes.length) { console.log(`\nNo se pudieron capturar (${faltantes.length}):`); for (const f of faltantes) console.log(` - ${f}`); process.exitCode = 1; }
