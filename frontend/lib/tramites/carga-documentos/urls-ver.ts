/**
 * Épica #14676 — URLs de blob del botón «Ver». Se sueltan pasado un rato (el visor de la pestaña nueva necesita
 * seguir leyéndolas) y todas juntas al cerrar la ventana de revisión.
 */
export const MS_REVOCAR_URL = 60_000;

const vigentes = new Map<string, ReturnType<typeof setTimeout>>();

export function registrarUrlVer(url: string): void {
  vigentes.set(
    url,
    setTimeout(() => {
      vigentes.delete(url);
      URL.revokeObjectURL(url);
    }, MS_REVOCAR_URL),
  );
}

export function liberarUrlsVer(): void {
  for (const [url, t] of vigentes) {
    clearTimeout(t);
    URL.revokeObjectURL(url);
  }
  vigentes.clear();
}
