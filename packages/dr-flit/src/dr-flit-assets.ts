/// <reference path="./assets.d.ts" />
/**
 * Imágenes de DR. FLIT servidas desde el paquete (las apps de la suite no comparten `public/`). Cada app
 * las empaqueta en su build como cualquier import de imagen. Épica #14791: WebP a 2× del tamaño en pantalla
 * (botón 64 px → 128 px, cabecera 40 px → 80 px) en lugar de los PNG de 464 KB y 79 KB.
 * - Botón flotante: personaje completo (1-03).
 * - Cabecera y burbujas: cabeza en círculo teal (1-02).
 */
import fab from "./assets/fab-launcher.webp";
import header from "./assets/header-avatar.webp";

/** Next da `StaticImageData`; Vitest y otros empaquetadores, la URL directa. */
function url(asset: string | { src: string }): string {
  return typeof asset === "string" ? asset : asset.src;
}

export const DR_FLIT_ASSETS = {
  fab: url(fab),
  header: url(header),
} as const;
