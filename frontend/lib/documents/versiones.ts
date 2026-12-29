/**
 * HU #15255 — documentos anteriores (solo Super Admin). Une las versiones que entrega el servidor con
 * los históricos que aún viajan en los adjuntos y reparte cada una en la fila de su documento vigente.
 */
import type { DocumentoVersionAnterior } from '@/lib/api/types/procedure-runtime';
import { mismoDocTipo } from './doc-tipo';
import { soloHistoricos } from './vigencia';

export interface DocumentoAnterior {
  id: string;
  tipo: string;
  nombre: string;
  filename: string;
  mimetype: string;
  uploadedAt: string;
  /** `null` cuando solo se conoce el adjunto histórico (sin registro de reemplazo). */
  replacedAt: string | null;
  replacedByName: string | null;
  motivo: string | null;
  replacementAttachmentId: string | null;
  /** `true` = se ve y se descarga por los endpoints de versiones. */
  esVersion: boolean;
}

export interface AdjuntoHistorico {
  id: string;
  tipo: string;
  filename: string;
  mimetype: string;
  uploadedAt: string;
  isHistorico?: boolean;
}

/** Fila en pantalla: su tipo y los ids de los adjuntos vigentes que representa. */
export interface FilaDocumento {
  key: string;
  tipo: string;
  ids: string[];
}

const fechaDe = (d: DocumentoAnterior) => new Date(d.replacedAt ?? d.uploadedAt).getTime();

/** De la más reciente a la más antigua. */
export function combinarAnteriores(
  versiones: readonly DocumentoVersionAnterior[],
  adjuntos: readonly AdjuntoHistorico[],
): DocumentoAnterior[] {
  const listadas = new Set(versiones.map((v) => v.versionId));
  const sueltos = soloHistoricos(adjuntos).filter((a) => !listadas.has(a.id));
  return [
    ...versiones.map((v) => ({
      id: v.versionId,
      tipo: v.tipo,
      nombre: v.nombre,
      filename: v.filename,
      mimetype: v.mimetype,
      uploadedAt: v.uploadedAt,
      replacedAt: v.replacedAt,
      replacedByName: v.replacedByName ?? null,
      motivo: v.motivo,
      replacementAttachmentId: v.replacementAttachmentId ?? null,
      esVersion: true,
    })),
    ...sueltos.map((a) => ({
      id: a.id,
      tipo: a.tipo,
      nombre: a.tipo,
      filename: a.filename,
      mimetype: a.mimetype,
      uploadedAt: a.uploadedAt,
      replacedAt: null,
      replacedByName: null,
      motivo: null,
      replacementAttachmentId: null,
      esVersion: false,
    })),
  ].sort((a, b) => fechaDe(b) - fechaDe(a));
}

/**
 * La fila se halla siguiendo la cadena de reemplazos hasta un adjunto en pantalla; si se corta
 * (p. ej. se retiró), la primera fila del mismo tipo. Lo que no tiene fila va en `sinFila`.
 */
export function repartirAnteriores(
  anteriores: readonly DocumentoAnterior[],
  filas: readonly FilaDocumento[],
): { porFila: Record<string, DocumentoAnterior[] | undefined>; sinFila: DocumentoAnterior[] } {
  const porId = new Map(anteriores.map((d) => [d.id, d]));
  const filaPorAdjunto = new Map(filas.flatMap((f) => f.ids.map((id) => [id, f.key] as const)));
  const porFila: Record<string, DocumentoAnterior[] | undefined> = {};
  const sinFila: DocumentoAnterior[] = [];

  for (const d of anteriores) {
    let actual = d.replacementAttachmentId;
    const vistos = new Set<string>();
    while (actual && !filaPorAdjunto.has(actual) && !vistos.has(actual)) {
      vistos.add(actual);
      actual = porId.get(actual)?.replacementAttachmentId ?? null;
    }
    const key =
      (actual ? filaPorAdjunto.get(actual) : undefined) ??
      filas.find((f) => mismoDocTipo(f.tipo, d.tipo))?.key;
    if (key) (porFila[key] ??= []).push(d);
    else sinFila.push(d);
  }
  return { porFila, sinFila };
}
