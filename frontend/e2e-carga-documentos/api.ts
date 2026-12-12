/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { API, CUENTAS } from './entorno';

export interface Sesion {
  token: string;
  email: string;
}

export interface Respuesta<T = unknown> {
  status: number;
  json: T;
  texto: string;
}

export async function iniciarSesion(cuenta: { email: string; password: string }): Promise<Sesion> {
  const r = await fetch(`${API}/api/v1/auth/login`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ email: cuenta.email, password: cuenta.password }),
  });
  const cuerpo = (await r.json().catch(() => ({}))) as { accessToken?: string };
  if (!r.ok || !cuerpo.accessToken) throw new Error(`login ${cuenta.email}: HTTP ${r.status}`);
  return { token: cuerpo.accessToken, email: cuenta.email };
}

export const sesionSuperAdmin = () => iniciarSesion(CUENTAS.superAdmin);

export interface OpcionesLlamada {
  cuerpo?: unknown;
  /** X-Tenant-Id: la compañía que elige el Super Admin. */
  tenant?: string;
  idempotencia?: string;
  form?: FormData;
}

export async function llamar<T = any>(
  sesion: Sesion,
  metodo: string,
  ruta: string,
  op: OpcionesLlamada = {},
): Promise<Respuesta<T>> {
  const headers: Record<string, string> = { authorization: `Bearer ${sesion.token}` };
  if (op.tenant) headers['x-tenant-id'] = op.tenant;
  if (op.idempotencia) headers['idempotency-key'] = op.idempotencia;
  let body: BodyInit | undefined;
  if (op.form) body = op.form;
  else if (op.cuerpo !== undefined) {
    headers['content-type'] = 'application/json';
    body = JSON.stringify(op.cuerpo);
  }
  const r = await fetch(`${API}${ruta}`, { method: metodo, headers, body });
  const texto = await r.text();
  let json: unknown = undefined;
  try {
    json = texto ? JSON.parse(texto) : undefined;
  } catch {
    json = undefined;
  }
  return { status: r.status, json: json as T, texto };
}

export const RUTA_CD = '/api/v1/tramites/carga-documentos';

/** Crea un lote por API (la misma llamada que hace la UI). */
export async function crearLote(
  sesion: Sesion,
  instanceIds: string[],
  origen: 'porTramite' | 'zip',
  tenant?: string,
  idempotencia = crypto.randomUUID(),
) {
  return llamar(sesion, 'POST', `${RUTA_CD}/lotes`, { cuerpo: { instanceIds, origen }, tenant, idempotencia });
}

export async function subirArchivo(
  sesion: Sesion,
  loteId: string,
  instanceId: string | null,
  nombre: string,
  contenido: Uint8Array,
  tipo = 'application/pdf',
  tenant?: string,
) {
  const form = new FormData();
  if (instanceId) form.append('instanceId', instanceId);
  form.append('file', new Blob([contenido as BlobPart], { type: tipo }), nombre);
  return llamar(sesion, 'POST', `${RUTA_CD}/lotes/${loteId}/archivos`, { form, tenant });
}

export async function esperarEstado(
  sesion: Sesion,
  loteId: string,
  estados: string[],
  tenant?: string,
  timeoutMs = 120_000,
): Promise<any> {
  const limite = Date.now() + timeoutMs;
  let ultimo: any;
  while (Date.now() < limite) {
    const r = await llamar(sesion, 'GET', `${RUTA_CD}/lotes/${loteId}`, { tenant });
    ultimo = r.json;
    const estado = (r.json as any)?.estado;
    if (estados.includes(estado)) return r.json;
    await new Promise((res) => setTimeout(res, 1000));
  }
  throw new Error(`El lote ${loteId} no llegó a ${estados.join('|')} (último: ${JSON.stringify(ultimo)?.slice(0, 300)})`);
}

/** Descarta un lote activo si lo hay (para dejar a una cuenta limpia antes de una prueba). */
export async function cancelarLoteActivo(sesion: Sesion, tenant?: string) {
  const r = await llamar<any>(sesion, 'GET', `${RUTA_CD}/lotes/activo`, { tenant });
  const id = r.status === 200 ? r.json?.id : null;
  if (id) await llamar(sesion, 'POST', `${RUTA_CD}/lotes/${id}/cancelar`, { tenant });
  return id as string | null;
}

/** Interruptor global de OCR de la carga masiva (solo Super Admin; el motivo es obligatorio). */
export async function fijarOcr(sa: Sesion, habilitado: boolean, motivo: string, maxZipMb?: number) {
  const r = await llamar(sa, "PUT", "/api/v1/admin/platform/carga-documentos-ocr", { cuerpo: { habilitado, motivo, ...(maxZipMb ? { maxZipMb } : {}) } });
  if (r.status !== 200) throw new Error(`No se pudo fijar el OCR: HTTP ${r.status} ${r.texto}`);
  return r.json as { habilitado: boolean; maxZipMb: number };
}
