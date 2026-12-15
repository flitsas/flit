/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import { adjuntos } from './verificar';
import { lit, sql } from './db';
import { cancelarLoteActivo, esperarEstado, llamar, RUTA_CD, subirArchivo, type Sesion } from './api';

/** Carga un documento por el camino INDIVIDUAL (el del botón de cada casilla), como lo haría la persona o la empresa. */
async function cargarIndividual(sesion: Sesion, tenant: string, instanceId: string, tipo: string, nombre: string, texto: string) {
  const form = new FormData();
  form.append('tipo', tipo);
  form.append('file', new Blob([pdfMinimo(texto) as BlobPart], { type: 'application/pdf' }), nombre);
  const r = await llamar(sesion, 'POST', `/api/v1/tramites/instances/${instanceId}/attachments`, { form, tenant });
  expect(r.status, r.texto).toBeLessThan(300);
}

/** Lote por trámite con un único archivo, llevado hasta la revisión. */
async function llegarARevision(ses: Sesion, instanceId: string, nombre: string, texto: string) {
  await cancelarLoteActivo(ses);
  const lote = await llamar<any>(ses, 'POST', `${RUTA_CD}/lotes`, { cuerpo: { instanceIds: [instanceId], origen: 'porTramite' }, idempotencia: crypto.randomUUID() });
  expect(lote.status, lote.texto).toBe(201);
  const id = lote.json.lote.id as string;
  expect((await subirArchivo(ses, id, instanceId, nombre, pdfMinimo(texto))).status).toBe(202);
  expect((await llamar(ses, 'POST', `${RUTA_CD}/lotes/${id}/iniciar`)).status).toBe(202);
  await esperarEstado(ses, id, ['listo_revision']);
  const rev = await llamar<any>(ses, 'GET', `${RUTA_CD}/lotes/${id}/revision`);
  const item = rev.json.tramites.flatMap((t: any) => t.archivos).find((a: any) => a.nombre === nombre);
  return { id, item, rev: rev.json };
}

const confirmar = async (ses: Sesion, id: string) => {
  expect((await llamar(ses, 'POST', `${RUTA_CD}/lotes/${id}/confirmar`)).status).toBe(202);
  return esperarEstado(ses, id, ['completado', 'completado_parcial', 'fallido']);
};

/**
 * AC6 · Conflictos: opción C (un tipo ya cargado NO se pisa salvo reemplazo marcado) y «gana quien carga primero» (lo cargado
 * por el cliente externo FLITO no se reemplaza nunca). Ambos se respetan de punta a punta, incluso si el conflicto aparece
 * DESPUÉS de la revisión (alguien carga mientras la persona revisa).
 */
test.describe('AC6 Conflictos', () => {
  test('AC6 opción C: un tipo ya cargado queda desmarcado como «ya cargado»; sin reemplazo no se pisa, con reemplazo sí (y se conserva la bitácora)', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    const [a, b] = await crearBorradores(sa, mundo.companias.A, 2);
    await cargarIndividual(g, mundo.companias.A, a.id, 'impronta', 'impronta-original.pdf', `original ${a.ref}`);
    await cargarIndividual(g, mundo.companias.A, b.id, 'impronta', 'impronta-original.pdf', `original ${b.ref}`);

    // (1) Sin reemplazo: queda como conflicto, desmarcado, y el original sigue vigente.
    const r1 = await llegarARevision(g, a.id, 'impronta.pdf', `nueva ${a.ref}`);
    expect(r1.item.motivoCodigo).toBe('ya_cargado');
    expect(r1.item.marcado).toBe(false);
    expect(r1.item.conflicto?.esFlito).toBe(false);
    expect(r1.item.conflicto?.reemplazable).toBe(true);
    // Sin nada marcado la confirmación se rechaza (no hay qué cargar): el original no se toca.
    const sinMarcas = await llamar<any>(g, 'POST', `${RUTA_CD}/lotes/${r1.id}/confirmar`);
    expect(sinMarcas.status).toBe(400);
    await cancelarLoteActivo(g);
    expect(adjuntos(a.id).map((x) => x.filename)).toEqual(['impronta-original.pdf']);

    // (2) Con reemplazo marcado en la revisión: entra el nuevo y el anterior se retira.
    const r2 = await llegarARevision(g, b.id, 'impronta.pdf', `nueva ${b.ref}`);
    expect(r2.item.motivoCodigo).toBe('ya_cargado');
    const p = await llamar(g, 'PATCH', `${RUTA_CD}/lotes/${r2.id}/revision`, { cuerpo: { decisiones: [{ archivoId: r2.item.archivoId, reemplazar: true }] } });
    expect(p.status, p.texto).toBe(200);
    const fin = await confirmar(g, r2.id);
    expect(['completado', 'completado_parcial']).toContain(fin.estado);
    const vigentes = adjuntos(b.id).map((x) => x.filename);
    expect(vigentes).toContain('impronta.pdf');
    const bit = sql(`SELECT payload->>'nuevo' FROM tramites.procedure_instance_events WHERE procedure_instance_id = ${lit(b.id)}::uuid
                     AND tipo = 'dato_modificado' AND payload->>'campo' = 'documento' ORDER BY created_at`).map((r) => r[0]).join(' | ');
    expect(bit).toMatch(/Reemplazado · impronta · impronta\.pdf/);
  });

  test('AC6 carrera: lo que otra persona carga ENTRE la revisión y la confirmación gana (no se pisa) y el lote lo informa', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const r = await llegarARevision(g, a.id, 'impronta.pdf', `carrera ${a.ref}`);
    expect(r.item.marcado, 'en la revisión estaba limpio y marcado').toBe(true);
    expect(r.item.motivoCodigo).toBeNull();
    await cargarIndividual(g, mundo.companias.A, a.id, 'impronta', 'la-de-otra-persona.pdf', `otra persona ${a.ref}`);
    const fin = await confirmar(g, r.id);
    expect(fin.estado).toBe('completado_parcial');
    expect(adjuntos(a.id).map((x) => x.filename), 'gana quien cargó primero').toEqual(['la-de-otra-persona.pdf']);
    const res = await llamar<any>(g, 'GET', `${RUTA_CD}/lotes/${r.id}/resultado`);
    expect(res.texto).toContain('ya_cargado');
  });

  test('AC6 gana quien carga primero: lo cargado por FLITO nunca se reemplaza, ni marcando reemplazar ni en la carrera', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    await cargarIndividual(g, mundo.companias.A, a.id, 'impronta', 'impronta-flito.pdf', `flito ${a.ref}`);
    sql(`UPDATE tramites.procedure_instance_attachments SET provider = 'flito' WHERE procedure_instance_id = ${lit(a.id)}::uuid AND tipo = 'impronta';`);

    const r = await llegarARevision(g, a.id, 'impronta.pdf', `intento ${a.ref}`);
    expect(r.item.motivoCodigo).toBe('ya_cargado_flito');
    expect(r.item.marcado).toBe(false);
    expect(r.item.conflicto?.esFlito).toBe(true);
    expect(r.item.conflicto?.reemplazable).toBe(false);
    // Intentar marcarlo para reemplazar no cambia nada en la confirmación.
    await llamar(g, 'PATCH', `${RUTA_CD}/lotes/${r.id}/revision`, { cuerpo: { decisiones: [{ archivoId: r.item.archivoId, incluir: true, reemplazar: true }] } });
    const conMarca = await llamar<any>(g, 'POST', `${RUTA_CD}/lotes/${r.id}/confirmar`);
    expect(conMarca.status, 'aunque se pida reemplazar, un adjunto de FLITO no es marcable: no hay nada que confirmar').toBe(400);
    await cancelarLoteActivo(g);
    const lista = adjuntos(a.id);
    expect(lista.map((x) => x.filename)).toEqual(['impronta-flito.pdf']);
    expect(lista[0]!.storagePath).toBeTruthy();
  });
});
