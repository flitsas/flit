import type { Page } from 'playwright/test';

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
    for (const el of Array.from(document.querySelectorAll('main *'))) {
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0) continue;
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
