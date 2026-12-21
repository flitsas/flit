'use client';

import { useEffect, useState } from 'react';

/**
 * Épica #14416 (responsive) — `true` por debajo del punto `sm` de Tailwind (640 px, celular).
 *
 * Se usa cuando un mismo control cambia de sitio según el ancho (p. ej. «Nuevo trámite» en la
 * cabecera en escritorio y debajo de los contadores en celular). Renderizar uno solo por ancho,
 * en vez de dos ocultos con CSS, evita tener dos botones con el mismo nombre en el DOM.
 *
 * Arranca en `false` (escritorio) para que el render del servidor y el primer render del cliente
 * coincidan; después se ajusta al ancho real en el montaje.
 */
const CONSULTA_MOVIL = '(max-width: 639.98px)';

export function useEsMovil(): boolean {
  const [esMovil, setEsMovil] = useState(false);

  useEffect(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    const mql = window.matchMedia(CONSULTA_MOVIL);
    const actualizar = () => setEsMovil(mql.matches);
    actualizar();
    mql.addEventListener('change', actualizar);
    return () => mql.removeEventListener('change', actualizar);
  }, []);

  return esMovil;
}
