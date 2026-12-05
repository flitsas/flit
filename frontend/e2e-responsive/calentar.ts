import { chromium, type FullConfig } from 'playwright/test';
import { RUTAS_RESPONSIVE } from './rutas';

/**
 * Épica #14416 — calentamiento antes de medir. El servidor de desarrollo compila en el cliente cada ruta la primera
 * vez que se abre en un navegador (decenas de segundos en pantallas grandes). Sin esto, la compilación cae dentro de
 * la prueba y la prueba agota el tiempo sin medir el diseño. Aquí cada ruta se abre una vez, con la sesión
 * guardada, antes de empezar.
 */
export default async function calentar(_config: FullConfig) {
  const baseURL = process.env.E2E_BASE_URL ?? 'http://localhost:3000';
  const storageState = process.env.E2E_STORAGE_STATE;
  const navegador = await chromium.launch({ headless: true });
  const contexto = await navegador.newContext({ baseURL, storageState, viewport: { width: 1440, height: 900 } });
  const pagina = await contexto.newPage();
  for (const { ruta } of RUTAS_RESPONSIVE) {
    try {
      await pagina.goto(ruta, { waitUntil: 'domcontentloaded', timeout: 180000 });
      await pagina.waitForTimeout(1500);
    } catch {
      // Una ruta que no carga aquí se verá en su propia prueba; el calentamiento no la oculta.
    }
  }
  await navegador.close();
}
