import { expect } from 'playwright/test';
import { test, rutaPermitida } from './helpers';
import { exigirSesion } from './helpers';
import { RUTAS_RESPONSIVE } from './rutas';

/**
 * Épica #14416 — área táctil mínima de 24 px (WCAG 2.5.8) en botones, enlaces de control, casillas y radios
 * por debajo de 1024 px. Los campos de texto no están en el alcance de la épica. Las casillas y radios ocultos
 * (sr-only) no cuentan: su control visual es otro elemento. Solo se mide en celular y tableta.
 */

const MINIMO = 24;

interface Objetivo {
  etiqueta: string;
  texto: string;
  ancho: number;
  alto: number;
}

async function objetivosPequenos(page: import('playwright/test').Page): Promise<Objetivo[]> {
  return page.evaluate((minimo) => {
    const salida: Objetivo[] = [];
    for (const el of Array.from(document.querySelectorAll('main *, header *'))) {
      if (!el.matches('button, [role="button"], [role="tab"], input[type="checkbox"], input[type="radio"], a[href]')) continue;
      if (el.classList.contains('sr-only')) continue;
      if (el.closest('[aria-hidden="true"]')) continue;
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden') continue;
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      // Enlace dentro de un párrafo o de texto corrido: la épica lo excluye (enlace en línea).
      if (el.tagName === 'A' && el.closest('p, li, td')) continue;
      // Enlace dentro de una frase (hay texto junto a él en el mismo bloque): texto en línea, excepción de WCAG 2.5.8.
      if (el.tagName === 'A' && el.parentElement && Array.from(el.parentElement.childNodes).some((n) => n.nodeType === 3 && (n.textContent ?? '').trim())) continue;
      // Enlaces legales del pie y de la miga de pan: texto en línea, fuera del criterio de 24 px de la épica.
      if (el.tagName === 'A' && el.closest('footer, [aria-label*="iga" i], [aria-label*="readcrumb" i]')) continue;
      if (r.width < minimo || r.height < minimo) {
        salida.push({
          etiqueta: el.tagName.toLowerCase() + (el.getAttribute('type') ? `[${el.getAttribute('type')}]` : ''),
          texto: (el.getAttribute('aria-label') ?? el.textContent ?? '').trim().slice(0, 40),
          ancho: Math.round(r.width),
          alto: Math.round(r.height),
        });
      }
    }
    return salida;
  }, MINIMO);
}

test.describe('Épica #14416 — áreas táctiles de 24 px por debajo de 1024 px', () => {
  test.beforeAll(() => {
    exigirSesion();
  });

  for (const { grupo, ruta } of RUTAS_RESPONSIVE) {
    test(`[${grupo}] ${ruta}: controles de al menos 24 px`, async ({ page, viewport }) => {
      test.skip(!viewport || viewport.width >= 1024, 'Solo celular y tableta.');
      test.skip(!rutaPermitida(ruta), 'Pantalla fuera del permiso del rol.');
      await page.goto(ruta, { waitUntil: 'domcontentloaded', timeout: 60000 });
      await page.locator('main, h1').first().waitFor({ timeout: 30000 }).catch(() => undefined);
      await page.waitForTimeout(2500);
      const pequenos = await objetivosPequenos(page);
      const detalle = pequenos
        .slice(0, 12)
        .map((o) => `${o.etiqueta} "${o.texto}" ${o.ancho}x${o.alto}`)
        .join(' | ');
      expect(pequenos, `Controles menores de 24 px en ${ruta} (${viewport?.width}px): ${detalle}`).toEqual([]);
    });
  }
});
