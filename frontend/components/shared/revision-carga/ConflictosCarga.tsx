'use client';

import type { ItemRevision, TramiteRevision } from '@/lib/tramites/carga-documentos/revision';

/**
 * Épica #14676 · HU 5.5 deja aquí el punto de enganche de la HU 5.6 (conflictos «ya cargado» y avisos de prenda).
 * Hoy el conflicto se ve solo como motivo + chip «Ya cargado» y la casilla ya manda `reemplazar` junto con `incluir`
 * (ver `cambioDeMarcado`). La HU 5.6 reemplaza estos dos componentes, sin tocar la fila ni la ventana:
 *  - `AvisoReemplazoMasivo`: el aviso de arriba «N trámites ya tienen ese documento cargado» + «Reemplazar en todos».
 *  - `AccionConflictoFila`: la interacción propia de la fila (p. ej. «Se reemplazará {archivo}»).
 */
export interface AvisoReemplazoMasivoProps {
  items: Record<string, ItemRevision>;
  deshabilitado: boolean;
  /** Decide sobre varios archivos a la vez (un solo PATCH agrupado). */
  decidirVarios: (archivoIds: readonly string[], cambio: { incluir?: boolean; reemplazar?: boolean }) => void;
}

export function AvisoReemplazoMasivo(props: AvisoReemplazoMasivoProps) {
  void props;
  return null;
}

export interface AccionConflictoFilaProps {
  item: ItemRevision;
  tramite: TramiteRevision | null;
}

export function AccionConflictoFila(props: AccionConflictoFilaProps) {
  void props;
  return null;
}
