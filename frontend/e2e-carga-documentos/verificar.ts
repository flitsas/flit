import { expect } from 'playwright/test';
import { FM_STUB } from './entorno';
import { lit, sql } from './db';

export interface AdjuntoDb {
  tipo: string;
  filename: string;
  source: string;
  ocrStatus: string;
  ocrReason: string;
  storagePath: string;
  uploadedBy: string;
}

/** Adjuntos de un trámite directo de la base (la verdad de lo que quedó guardado). */
export function adjuntos(instanceId: string): AdjuntoDb[] {
  return sql(`SELECT tipo, filename, source, COALESCE(ocr_status,''), COALESCE(ocr_reason,''), storage_path, COALESCE(uploaded_by::text,'')
              FROM tramites.procedure_instance_attachments WHERE procedure_instance_id = ${lit(instanceId)}::uuid ORDER BY uploaded_at`).map(
    ([tipo, filename, source, ocrStatus, ocrReason, storagePath, uploadedBy]) => ({ tipo, filename, source, ocrStatus, ocrReason, storagePath, uploadedBy }),
  );
}

/** Bitácora «Cargado · tipo · archivo» (eventos dato_modificado de documento) de un trámite. */
export function bitacoraDocumentos(instanceId: string): string[] {
  return sql(`SELECT payload->>'nuevo' FROM tramites.procedure_instance_events
              WHERE procedure_instance_id = ${lit(instanceId)}::uuid AND tipo = 'dato_modificado' AND payload->>'campo' = 'documento' ORDER BY created_at`).map((r) => r[0]);
}

/** El objeto guardado existe en el STUB (y solo allí): la prueba de que nada fue a un almacenamiento real. */
export async function existeEnStub(storagePath: string): Promise<boolean> {
  const r = await fetch(`${FM_STUB}/upload/${storagePath}`);
  return r.status === 200 && (await r.arrayBuffer()).byteLength > 0;
}

export async function afirmarGuardadoEnStub(lista: AdjuntoDb[]) {
  for (const a of lista) expect(await existeEnStub(a.storagePath), `el adjunto ${a.filename} debe estar en el stub`).toBe(true);
}

export const tipos = (lista: AdjuntoDb[]) => lista.map((a) => a.tipo).sort();
