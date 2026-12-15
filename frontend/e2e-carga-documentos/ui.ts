/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { expect, type BrowserContext, type Page, type TestInfo } from 'playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { CARPETA_CAPTURAS } from './entorno';

/** Archivo en memoria para `setInputFiles`. */
export interface ArchivoMem {
  name: string;
  mimeType: string;
  buffer: Buffer;
}

export const pdf = (name: string, buffer: Buffer): ArchivoMem => ({ name, mimeType: 'application/pdf', buffer });

/** Captura por paso: `<AC>/<n>-<paso>.png` dentro de test-results (ignorada por git). */
export async function capturar(page: Page, info: TestInfo, paso: string) {
  const dir = join(CARPETA_CAPTURAS, info.project.name, info.title.replace(/[^\w.-]+/g, '_').slice(0, 70));
  mkdirSync(dir, { recursive: true });
  const n = String(((info as any)._pasoCaptura = ((info as any)._pasoCaptura ?? 0) + 1)).padStart(2, '0');
  await page.screenshot({ path: join(dir, `${n}-${paso.replace(/[^\w.-]+/g, '_')}.png`), fullPage: false });
}

/** Entra por el formulario real (espera la hidratación antes de escribir: `networkidle`). */
export async function entrar(page: Page, cuenta: { email: string; password: string }) {
  await page.goto('/login', { waitUntil: 'networkidle' });
  await page.locator('#login-email').fill(cuenta.email);
  await page.locator('#login-password').fill(cuenta.password);
  await page.locator('form[aria-label="Iniciar sesión"] button[type=submit]').click();
  await page.waitForURL((u) => !u.pathname.startsWith('/login'), { timeout: 60_000 });
}

/** Guarda la sesión de una cuenta en un archivo (la cookie la cifra el servidor) para reusarla entre pruebas. */
export async function guardarSesion(context: BrowserContext, ruta: string) {
  await context.storageState({ path: ruta });
}

/** Abre el listado y filtra por las referencias (el buscador acepta varias separadas por coma): deja solo esas filas. */
export async function listadoFiltrado(page: Page, refs: string[]) {
  await page.goto('/tramites', { waitUntil: 'networkidle', timeout: 180_000 });
  const caja = page.getByPlaceholder(/Radicado, placa o VIN/i);
  await caja.fill(refs.join(','));
  await caja.press('Enter');
  for (const ref of refs) {
    await expect(page.getByRole('checkbox', { name: `Seleccionar el trámite ${ref}` })).toBeVisible({ timeout: 60_000 });
  }
  await page.waitForLoadState('networkidle');
}

export async function marcar(page: Page, refs: string[]) {
  for (const [i, ref] of refs.entries()) {
    const casilla = page.getByRole('checkbox', { name: `Seleccionar el trámite ${ref}` });
    // Al marcar la primera aparece la barra de selección y la tabla baja: se espera a que se asiente antes de cada clic.
    await page.waitForTimeout(400);
    await casilla.evaluate((el) => el.scrollIntoView({ block: 'center' }));
    await casilla.click();
    await expect(casilla).toBeChecked();
    await expect(page.getByText(new RegExp(`${i + 1}\\s+trámites?\\s+seleccionados?`))).toBeVisible();
  }
}

export const botonCargar = (page: Page) => page.getByRole('button', { name: /^Cargar documentos/ });
export const ventanaCarga = (page: Page) => page.getByRole('dialog', { name: /Cargar documentos/ });

export async function abrirVentanaCarga(page: Page, n: number) {
  await botonCargar(page).click();
  await expect(page.getByRole('dialog').getByText(new RegExp(`Cargar documentos · ${n} trámites?`))).toBeVisible({ timeout: 30_000 });
  // Esperar a que los faltantes terminen de calcularse.
  await expect(page.getByText('Buscando lo que falta en tus trámites…')).toBeHidden({ timeout: 60_000 });
}

/** Suelta archivos en la zona de la fila del trámite (el input oculto de la zona). */
export async function soltarEnFila(page: Page, ref: string, archivos: ArchivoMem[]) {
  await page.getByTestId(`input-archivos-${ref}`).setInputFiles(archivos);
}

export async function analizar(page: Page) {
  await page.getByRole('button', { name: 'Analizar documentos' }).click();
}

/** Tarjeta flotante «Carga de documentos». */
export const tarjeta = (page: Page) => page.getByRole('region', { name: 'Carga de documentos' });

export async function esperarRevision(page: Page) {
  await expect(tarjeta(page).getByRole('button', { name: 'Revisar' })).toBeVisible({ timeout: 180_000 });
}

export async function abrirRevision(page: Page) {
  await tarjeta(page).getByRole('button', { name: 'Revisar' }).click();
  await expect(page.getByRole('dialog').getByText('Revisa antes de cargar')).toBeVisible({ timeout: 30_000 });
  await expect(page.getByTestId('fila-archivo-revision').first()).toBeVisible({ timeout: 60_000 });
}

export const filaRevision = (page: Page, nombre: string) =>
  page.getByTestId('fila-archivo-revision').filter({ hasText: nombre });

export async function confirmarCarga(page: Page) {
  await page.getByRole('dialog').getByRole('button', { name: /^Cargar \d/ }).click();
}

export async function esperarResultado(page: Page) {
  const dlg = page.getByRole('dialog');
  await expect(dlg.getByText('Carga terminada').first()).toBeVisible({ timeout: 180_000 });
  await expect(page.getByTestId('resultado-cifras')).toBeVisible({ timeout: 60_000 });
}

/** Sin desborde horizontal de la página (criterio de la épica #14416). */
export async function sinDesborde(page: Page) {
  const r = await page.evaluate(() => ({ ancho: document.documentElement.scrollWidth, ventana: window.innerWidth }));
  expect(r.ancho, `la página desborda a ${r.ventana}px`).toBeLessThanOrEqual(r.ventana + 1);
}
