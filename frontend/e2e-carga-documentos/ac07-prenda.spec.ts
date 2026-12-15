/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import { adjuntos } from './verificar';
import { cancelarLoteActivo, esperarEstado, llamar, RUTA_CD, subirArchivo } from './api';

/**
 * AC7 · Prenda sin decisión: el documento de prenda NUNCA se adjunta (ni por nombre, ni por selector, ni marcándolo a la fuerza);
 * los demás documentos del mismo lote sí se cargan.
 */
test.describe('AC7 Prenda sin decisión', () => {
  test('AC7 el documento de prenda queda sin marcar con motivo prenda_sin_decision, no se puede forzar y no se adjunta', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    await cancelarLoteActivo(g);
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const lote = await llamar<any>(g, 'POST', `${RUTA_CD}/lotes`, { cuerpo: { instanceIds: [a.id], origen: 'porTramite' }, idempotencia: crypto.randomUUID() });
    expect(lote.status, lote.texto).toBe(201);
    const id = lote.json.lote.id as string;
    expect((await subirArchivo(g, id, a.id, 'prenda_registro.pdf', pdfMinimo(`prenda ${a.ref}`))).status).toBe(202);
    expect((await subirArchivo(g, id, a.id, 'impronta.pdf', pdfMinimo(`impronta ${a.ref}`))).status).toBe(202);
    expect((await llamar(g, 'POST', `${RUTA_CD}/lotes/${id}/iniciar`)).status).toBe(202);
    await esperarEstado(g, id, ['listo_revision']);

    const rev = await llamar<any>(g, 'GET', `${RUTA_CD}/lotes/${id}/revision`);
    const items = [...rev.json.tramites.flatMap((t: any) => t.archivos), ...rev.json.sinAsignar];
    const prenda = items.find((x: any) => x.nombre === 'prenda_registro.pdf');
    const impronta = items.find((x: any) => x.nombre === 'impronta.pdf');
    expect(prenda.motivoCodigo).toBe('prenda_sin_decision');
    expect(prenda.marcado).toBe(false);
    expect(prenda.marcable).toBe(false);
    expect(impronta.marcado).toBe(true);

    // Forzarlo marcándolo tampoco lo adjunta.
    await llamar(g, 'PATCH', `${RUTA_CD}/lotes/${id}/revision`, { cuerpo: { decisiones: [{ archivoId: prenda.archivoId, incluir: true }] } });
    expect((await llamar(g, 'POST', `${RUTA_CD}/lotes/${id}/confirmar`)).status).toBe(202);
    const fin = await esperarEstado(g, id, ['completado', 'completado_parcial']);
    expect(['completado', 'completado_parcial']).toContain(fin.estado);

    const lista = adjuntos(a.id);
    expect(lista.map((x) => x.tipo)).toEqual(['impronta']);
    expect(lista.some((x) => x.tipo.startsWith('prenda'))).toBe(false);
  });
});
