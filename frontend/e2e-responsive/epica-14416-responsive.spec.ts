import { expect } from 'playwright/test';
import { test, rutaPermitida } from './helpers';
import {
  describirDesbordes,
  desbordesFueraDelViewport,
  exigirSesion,
  paginaDesplazaDeLado,
} from './helpers';
import { RUTAS_RESPONSIVE, RUTA_BANDEJA } from './rutas';

/**
 * Épica #14416 — responsive de la suite. Medición objetiva por ancho (375 / 768 / 1440 px):
 *  - nada se sale del viewport en ninguna ruta de la lista, salvo dentro de un contenedor con scroll propio;
 *  - «Nuevo trámite» existe UNA sola vez: en la cabecera desde 640 px y debajo de los contadores,
 *    a lo ancho, por debajo de 640 px;
 *  - zoom del 200 % sobre la bandeja sin desborde.
 *
 * Requiere una sesión real de prueba en E2E_STORAGE_STATE. La app corriendo en `baseURL`
 * (por defecto http://localhost:3000). Se ejecuta con: pnpm test:responsive
 */

const RUTA = RUTA_BANDEJA;

test.describe('Épica #14416 — medición responsive de la suite', () => {
  test.beforeAll(() => {
    exigirSesion();
  });

  for (const { grupo, ruta } of RUTAS_RESPONSIVE) {
    test(`[${grupo}] ${ruta}: nada se sale del viewport`, async ({ page, viewport }) => {
      test.skip(!rutaPermitida(ruta), 'Pantalla fuera del permiso del rol.');
      await page.goto(ruta, { waitUntil: 'domcontentloaded', timeout: 60000 });
      await page.locator('main, h1').first().waitFor({ timeout: 30000 });
      await page.waitForTimeout(2000);
      const ancho = viewport?.width ?? 0;
      const fuera = await desbordesFueraDelViewport(page);
      expect(fuera, describirDesbordes(ruta, ancho, fuera)).toEqual([]);
      expect(await paginaDesplazaDeLado(page), `La página se desplaza de lado en ${ruta} a ${ancho}px`).toBe(false);
    });
  }

  test('nada se sale del viewport en la bandeja (con título)', async ({ page }) => {
    await page.goto(RUTA);
    await expect(page.getByRole('heading', { name: /Gestión Integral de trámites/ })).toBeVisible();
    expect(await desbordesFueraDelViewport(page)).toEqual([]);
  });

  test('«Nuevo trámite» aparece una sola vez según el ancho', async ({ page, viewport }) => {
    await page.goto(RUTA);
    const boton = page.getByRole('button', { name: 'Nuevo trámite' });
    await expect(boton).toHaveCount(1);
    await expect(boton).toBeVisible();

    const ancho = viewport?.width ?? 1440;
    if (ancho < 640) {
      // Celular: a lo ancho, debajo de los contadores (la franja de estados está antes en el DOM).
      const box = await boton.boundingBox();
      expect(box).not.toBeNull();
      expect(box!.width).toBeGreaterThanOrEqual(ancho * 0.8);
      const franja = page.getByRole('group', { name: 'Estados de los trámites' });
      await franja.waitFor({ timeout: 60000 });
      const yFranja = (await franja.boundingBox())?.y ?? 0;
      expect(box!.y).toBeGreaterThan(yFranja);
    }
  });

  test('la búsqueda va a lo ancho en celular', async ({ page, viewport }) => {
    await page.goto(RUTA);
    const busqueda = page.getByRole('searchbox', { name: 'Buscar trámites' });
    await expect(busqueda).toBeVisible();
    const ancho = viewport?.width ?? 1440;
    if (ancho < 640) {
      const box = await busqueda.boundingBox();
      expect(box!.width).toBeGreaterThanOrEqual(ancho * 0.7);
    }
  });
});

// Zoom 200 %: a 1440 px de ventana equivale a 720 px efectivos. Se emula con el viewport efectivo y
// un factor de escala doble, que es lo que el navegador hace al ampliar.
test.describe('Épica #14416 — zoom del 200 % en la bandeja', () => {
  test.use({ viewport: { width: 720, height: 450 }, deviceScaleFactor: 2 });

  test.beforeAll(() => {
    exigirSesion();
  });

  test('sin desborde horizontal y con contenido accionable', async ({ page }, info) => {
    test.skip(!info.project.name.startsWith('escritorio'), 'El zoom se mide una sola vez, en el proyecto de escritorio.');
    await page.goto(RUTA);
    await expect(page.getByRole('heading', { name: /Gestión Integral de trámites/ })).toBeVisible();
    expect(await page.evaluate(() => window.innerWidth)).toBe(720);
    const fuera = await desbordesFueraDelViewport(page);
    expect(fuera, describirDesbordes(RUTA, 720, fuera)).toEqual([]);
    expect(await paginaDesplazaDeLado(page), 'La bandeja se desplaza de lado a zoom 200 %').toBe(false);
    await expect(page.getByRole('searchbox', { name: 'Buscar trámites' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Nuevo trámite' })).toBeVisible();
  });
});
