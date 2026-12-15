/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores, forzarEstado } from './datos';
import { pdfMinimo } from './fixtures';
import { adjuntos } from './verificar';
import { cancelarLoteActivo, esperarEstado, llamar, RUTA_CD, subirArchivo } from './api';

/**
 * AC8 · Estado no editable a mitad del flujo: entre la revisión y la confirmación un trámite pasa a «entregado» (otra persona
 * lo envió). Ese ítem falla con una razón clara y el resto SÍ se carga.
 */
test.describe('AC8 Estado no editable a mitad del flujo', () => {
  test('AC8 el trámite que dejó de ser editable falla con motivo claro y los demás se cargan', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    await cancelarLoteActivo(g);
    const [t1, t2, t3] = await crearBorradores(sa, mundo.companias.A, 3);
    const lote = await llamar<any>(g, 'POST', `${RUTA_CD}/lotes`, { cuerpo: { instanceIds: [t1.id, t2.id, t3.id], origen: 'porTramite' }, idempotencia: crypto.randomUUID() });
    expect(lote.status, lote.texto).toBe(201);
    const id = lote.json.lote.id as string;
    for (const t of [t1, t2, t3]) expect((await subirArchivo(g, id, t.id, 'impronta.pdf', pdfMinimo(`estado ${t.ref}`))).status).toBe(202);
    expect((await llamar(g, 'POST', `${RUTA_CD}/lotes/${id}/iniciar`)).status).toBe(202);
    await esperarEstado(g, id, ['listo_revision']);
    const rev = await llamar<any>(g, 'GET', `${RUTA_CD}/lotes/${id}/revision`);
    expect(JSON.stringify(rev.json.resumen)).toBeTruthy();

    forzarEstado(t2.id, 'entregado'); // otra persona lo envió mientras se revisaba

    expect((await llamar(g, 'POST', `${RUTA_CD}/lotes/${id}/confirmar`)).status).toBe(202);
    const fin = await esperarEstado(g, id, ['completado', 'completado_parcial', 'fallido']);
    expect(fin.estado).toBe('completado_parcial');

    const res = await llamar<any>(g, 'GET', `${RUTA_CD}/lotes/${id}/resultado`);
    expect(res.status).toBe(200);
    expect(res.texto).toContain('El trámite ya no admite cambios.');
    expect(res.texto).toContain('estado_no_editable');
    expect(adjuntos(t1.id).map((x) => x.tipo)).toEqual(['impronta']);
    expect(adjuntos(t2.id), 'el trámite que cambió de estado no recibe nada').toHaveLength(0);
    expect(adjuntos(t3.id).map((x) => x.tipo)).toEqual(['impronta']);
  });
});
