import { test, expect, type Page } from 'playwright/test';

/**
 * Épica #14416 — responsive de la suite. Medición objetiva por ancho (375 / 768 / 1440 px):
 *  - nada se sale del viewport en la bandeja de trámites, salvo dentro de un contenedor con scroll
 *    propio (las tablas anchas lo tienen);
 *  - «Nuevo trámite» existe UNA sola vez: en la cabecera desde 640 px y debajo de los contadores,
 *    a lo ancho, por debajo de 640 px.
 *
 * Requiere una sesión real de prueba en E2E_STORAGE_STATE (el stub `flit:authed` ya no basta). La app corriendo en
 * `baseURL` (por defecto http://localhost:3000). Se ejecuta con:
 *   pnpm exec playwright test -c playwright.responsive.config.ts
 */

const RUTA = '/tramites';

/** Elementos visibles que se salen del viewport y no están dentro de un contenedor con scroll horizontal. */
async function desbordesFueraDelViewport(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const ancho = window.innerWidth;
    const conScroll = (el: Element | null): boolean => {
      for (let n: Element | null = el; n; n = n.parentElement) {
        const ov = getComputedStyle(n).overflowX;
        if (ov === 'auto' || ov === 'scroll') return true;
      }
      return false;
    };
    const fuera: string[] = [];
    for (const el of Array.from(document.querySelectorAll('main *'))) {
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      if (r.right > ancho + 1 && !conScroll(el)) {
        const id = el.id ? `#${el.id}` : '';
        const cls = (el.getAttribute('class') ?? '').split(' ').slice(0, 2).join('.');
        fuera.push(`${el.tagName.toLowerCase()}${id}.${cls} right=${Math.round(r.right)}`);
        if (fuera.length >= 10) break;
      }
    }
    return fuera;
  });
}

test.describe('Épica #14416 — bandeja de trámites en distintos anchos', () => {
  test.beforeAll(() => {
    if (!process.env.E2E_STORAGE_STATE) {
      throw new Error('Falta E2E_STORAGE_STATE: ruta a una sesión de prueba (storageState) para la bandeja.');
    }
  });

  test('nada se sale del viewport en la bandeja', async ({ page }) => {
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
