/**
 * Épica #14781 — dispara en el navegador la descarga de un blob ya recibido (patrón de
 * `CertificadoIdentidadAccion`). No-op en SSR. El objectURL y el enlace se liberan siempre,
 * también si el navegador lanza al hacer clic.
 */
export function guardarBlob(blob: Blob, filename: string): void {
  if (typeof document === 'undefined' || typeof URL.createObjectURL !== 'function') return;
  const objectUrl = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = objectUrl;
  a.download = filename;
  document.body.appendChild(a);
  try {
    a.click();
  } finally {
    a.remove();
    URL.revokeObjectURL(objectUrl);
  }
}
