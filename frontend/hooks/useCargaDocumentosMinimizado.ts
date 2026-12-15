'use client';

import { useCallback, useState } from 'react';

/**
 * Épica #14676 · HU 5.4 — estado «minimizado» de la tarjeta de carga de documentos, recordado por lote
 * (misma mecánica que `useLoteDescargaMinimizado`, con su propia clave): un lote nuevo aparece abierto.
 * Todo acceso al storage va en try/catch; sin storage el estado queda en memoria.
 */
export const CLAVE_CARGA_MINIMIZADA = 'flit.carga-documentos.minimizado';

function leer(loteId: string): boolean {
  try {
    return window.localStorage.getItem(CLAVE_CARGA_MINIMIZADA) === loteId;
  } catch {
    return false;
  }
}

function escribir(loteId: string, minimizado: boolean): void {
  try {
    if (minimizado) window.localStorage.setItem(CLAVE_CARGA_MINIMIZADA, loteId);
    else if (window.localStorage.getItem(CLAVE_CARGA_MINIMIZADA) === loteId) {
      window.localStorage.removeItem(CLAVE_CARGA_MINIMIZADA);
    }
  } catch {
    /* sin storage */
  }
}

export function useCargaDocumentosMinimizado(loteId: string | null): [boolean, (minimizado: boolean) => void] {
  const [estado, setEstado] = useState<{ id: string | null; minimizado: boolean }>(() => ({
    id: loteId,
    minimizado: loteId ? leer(loteId) : false,
  }));
  let actual = estado;
  if (estado.id !== loteId) {
    actual = { id: loteId, minimizado: loteId ? leer(loteId) : false };
    setEstado(actual);
  }
  const fijar = useCallback(
    (minimizado: boolean) => {
      if (!loteId) return;
      escribir(loteId, minimizado);
      setEstado({ id: loteId, minimizado });
    },
    [loteId],
  );
  return [actual.minimizado, fijar];
}
