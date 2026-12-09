/**
 * Feature B (oleada 5) — copia de `frontend/lib/guardar-blob.ts` (Trámites).
 * Épica #14781 — dispara en el navegador la descarga de un blob ya recibido (patrón de
 * `CertificadoIdentidadAccion`). No-op en SSR. El enlace se quita al instante y el objectURL se libera
 * 1 s después, siempre (también si el clic lanza).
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
    // Diferido: un revoke inmediato puede cancelar o truncar la descarga en iOS Safari.
    setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
  }
}
