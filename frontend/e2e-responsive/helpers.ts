import { readFileSync } from 'node:fs';
import { test as base, expect } from 'playwright/test';
import type { Page } from 'playwright/test';

/** Clave donde la app guarda el último momento de actividad (lib/session/activity-heartbeat.ts). */
const CLAVE_ACTIVIDAD = 'flit:session:activity-at';

/**
 * `test` con la sesión marcada como activa en cada carga. El cierre por inactividad de la app lee esa marca
 * del almacenamiento de la sesión guardada: sin esto, una sesión generada horas antes se cierra al abrirse y
 * las pantallas redirigen al ingreso. Solo afecta a las pruebas de medición.
 */
export const test = base.extend({
  page: async ({ page }, entregar) => {
    await page.addInitScript((clave) => {
      try {
        window.localStorage.setItem(clave, String(Date.now()));
      } catch {
        /* sin almacenamiento: la página decidirá sola */
      }
    }, CLAVE_ACTIVIDAD);
    await entregar(page);
  },
});

export { expect };

/** Anchos de la épica #14416 (celular, tableta, escritorio). */
export const ANCHOS = [375, 768, 1440] as const;

export function exigirSesion(): void {
  if (!process.env.E2E_STORAGE_STATE) {
    throw new Error(
      'Falta E2E_STORAGE_STATE: ruta a una sesión de prueba (storageState). Ver frontend/e2e-responsive/README.md.',
    );
  }
}

/** Elementos visibles que se salen del viewport y no están dentro de un contenedor con scroll horizontal. */
export async function desbordesFueraDelViewport(page: Page, limite = 10): Promise<string[]> {
  return page.evaluate((max) => {
    const ancho = window.innerWidth;
    const conScroll = (el: Element | null): boolean => {
      for (let n: Element | null = el; n; n = n.parentElement) {
        const ov = getComputedStyle(n).overflowX;
        if (ov === 'auto' || ov === 'scroll') return true;
      }
      return false;
    };
    const fuera: string[] = [];
    const raiz = document.querySelector('main') ?? document.body;
    for (const el of Array.from(raiz.querySelectorAll('*'))) {
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
      if (el.closest('[aria-hidden="true"]')) continue;
      if (r.right > ancho + 1 && !conScroll(el)) {
        const id = el.id ? `#${el.id}` : '';
        const cls = (el.getAttribute('class') ?? '').split(' ').slice(0, 2).join('.');
        fuera.push(`${el.tagName.toLowerCase()}${id}.${cls} right=${Math.round(r.right)}`);
        if (fuera.length >= max) break;
      }
    }
    return fuera;
  }, limite);
}

/** true si la página entera se desplaza de lado (scrollWidth del documento mayor que el viewport). */
export async function paginaDesplazaDeLado(page: Page): Promise<boolean> {
  return page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
}

/** Mensaje de reporte: ruta, ancho y primeros elementos que se salen. */
export function describirDesbordes(ruta: string, ancho: number, fuera: string[]): string {
  return fuera.length === 0 ? '' : `Desborde en ${ruta} a ${ancho}px: ${fuera.join(' | ')}`;
}

/**
 * Épica #14416 — filtro por rol. Si RUTAS_PERMITIDAS apunta a un JSON con la lista de rutas que el rol puede abrir,
 * las pruebas solo miden esas pantallas. Una pantalla que el rol no puede abrir redirige, no es un defecto de diseño.
 */
export function rutaPermitida(ruta: string): boolean {
  const archivo = process.env.RUTAS_PERMITIDAS;
  if (!archivo) return true;
  const lista: string[] = JSON.parse(readFileSync(archivo, 'utf8'));
  return lista.includes(ruta);
}
