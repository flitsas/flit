/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo, zipPorCarpetas, escribirFixture } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, botonCargar, capturar, confirmarCarga, esperarResultado, esperarRevision,
  listadoFiltrado, marcar, pdf, soltarEnFila,
} from './ui';
import { adjuntos } from './verificar';
import { cancelarLoteActivo, crearLote, esperarEstado, llamar, RUTA_CD, subirArchivo } from './api';

const NO_ENCONTRADO = 'No encontramos este trámite entre los seleccionados.';

/**
 * AC2 · Super Admin con compañía elegida: eligió A. Solo ve y puede cargar trámites de A. Un zip con una carpeta de B termina
 * como «Carpeta sin trámite», sin pistas de que existe.
 */
test.describe('AC2 Super Admin con compañía elegida', () => {
  test('AC2 Super Admin: con trámites de A y B marcados el botón pide elegir compañía; con solo A carga POR TRÁMITE', async ({ mundo, sa, paginaComo }, info) => {
    await cancelarLoteActivo(sa, mundo.companias.A);
    const [a1, a2] = await crearBorradores(sa, mundo.companias.A, 2);
    const [b1] = await crearBorradores(sa, mundo.companias.B, 1);
    const page = await paginaComo('superAdmin');

    await test.step('marcar trámites de DOS compañías: el botón queda deshabilitado con su motivo', async () => {
      await listadoFiltrado(page, [a1.ref, a2.ref, b1.ref]);
      await marcar(page, [a1.ref, a2.ref, b1.ref]);
      await expect(botonCargar(page)).toBeDisabled();
      await expect(page.getByText(/la carga es de una sola compañía a la vez/i)).toBeVisible();
      await capturar(page, info, 'dos-companias-boton-deshabilitado');
    });
    await test.step('desmarcar B: queda solo A y se abre la ventana con «Compañía: …A»', async () => {
      await page.getByRole('checkbox', { name: `Seleccionar el trámite ${b1.ref}` }).click();
      await expect(botonCargar(page)).toBeEnabled();
      await abrirVentanaCarga(page, 2);
      await expect(page.getByRole('dialog').getByText('Compañía: E2E CARGA Compania A')).toBeVisible();
      await capturar(page, info, 'ventana-compania-A');
    });
    await test.step('soltar documentos por trámite, analizar, revisar y confirmar', async () => {
      for (const t of [a1, a2]) {
        await soltarEnFila(page, t.ref, [pdf('impronta.pdf', pdfMinimo(`i ${t.ref}`)), pdf('factura.pdf', pdfMinimo(`f ${t.ref}`))]);
      }
      await analizar(page);
      await esperarRevision(page);
      await abrirRevision(page);
      await capturar(page, info, 'revision');
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');
    });
    await test.step('solo los trámites de A recibieron documentos', async () => {
      expect(adjuntos(a1.id).map((x) => x.tipo).sort()).toEqual(['factura', 'impronta']);
      expect(adjuntos(a2.id).map((x) => x.tipo).sort()).toEqual(['factura', 'impronta']);
      expect(adjuntos(b1.id)).toHaveLength(0);
    });
  });

  test('AC2 Super Admin: ZIP con una carpeta de B desde la UI termina «sin trámite» sin pistas (D1 corregido: el zip viaja con X-Tenant-Id)', async ({ mundo, sa, paginaComo }, info) => {
    await cancelarLoteActivo(sa, mundo.companias.A);
    const [a1, a2] = await crearBorradores(sa, mundo.companias.A, 2);
    const [b1] = await crearBorradores(sa, mundo.companias.B, 1);
    const page = await paginaComo('superAdmin');
    await listadoFiltrado(page, [a1.ref, a2.ref]);
    await marcar(page, [a1.ref, a2.ref]);
    await abrirVentanaCarga(page, 2);
    const zip = zipPorCarpetas({
      [`${a1.ref}_${a1.placa}`]: { 'impronta.pdf': pdfMinimo(`a1 ${a1.ref}`), 'factura.pdf': pdfMinimo(`a1f ${a1.ref}`) },
      [`${a2.ref}_${a2.placa}`]: { 'impronta.pdf': pdfMinimo(`a2 ${a2.ref}`), 'factura.pdf': pdfMinimo(`a2f ${a2.ref}`) },
      [`${b1.ref}_${b1.placa}`]: { 'impronta.pdf': pdfMinimo(`b1 ${b1.ref}`) },
    });
    await page.getByRole('tab', { name: 'Zip con plantilla' }).click();
    await page.getByLabel('Elegir el zip de la plantilla').setInputFiles(escribirFixture('ac2-zip-con-carpeta-de-b.zip', zip));
    await capturar(page, info, 'zip-subiendo');
    await expect(page.getByText('Zip listo para analizar.')).toBeVisible({ timeout: 60_000 });
    await analizar(page);
    await esperarRevision(page);
    await abrirRevision(page);
    await expect(page.getByText('Carpeta sin trámite')).toBeVisible();
    const cuerpo = (await page.getByRole('dialog').innerText()).toLowerCase();
    expect(cuerpo).not.toContain('compania b');
    // La placa de B solo puede aparecer dentro del nombre de carpeta que el propio usuario escribió en su zip
    // (eco de su entrada, igual que con una carpeta inexistente); nunca como dato resuelto del trámite de B.
    const placaB = b1.placa.toLowerCase();
    const carpetaB = `${b1.ref}_${b1.placa}`.toLowerCase();
    expect(cuerpo.split(placaB).length - 1).toBe(cuerpo.split(carpetaB).length - 1);
    expect(cuerpo).toContain(NO_ENCONTRADO.toLowerCase());
    await capturar(page, info, 'revision-carpeta-sin-tramite');
    await confirmarCarga(page);
    await esperarResultado(page);
    const noCargados = page.getByTestId('tabla-no-cargados');
    await expect(noCargados).toContainText('Sin trámite');
    await expect(noCargados).toContainText('No corresponde a un trámite seleccionado.');
    expect((await noCargados.innerText()).toLowerCase()).not.toMatch(/otra compa|existe|compania b/);
    expect(adjuntos(b1.id)).toHaveLength(0);
  });

  test('AC2 Super Admin por API: ZIP con carpeta de B → «Carpeta sin trámite», sin pistas, y solo A recibe documentos', async ({ mundo, sa }) => {
    await cancelarLoteActivo(sa, mundo.companias.A);
    const [a1] = await crearBorradores(sa, mundo.companias.A, 1);
    const [b1] = await crearBorradores(sa, mundo.companias.B, 1);
    const A = mundo.companias.A;
    const lote = await crearLote(sa, [a1.id], 'zip', A);
    expect(lote.status).toBe(201);
    const id = lote.json.lote.id;
    const zip = zipPorCarpetas({
      [`${a1.ref}_${a1.placa}`]: { 'impronta.pdf': pdfMinimo(`api a1 ${a1.ref}`) },
      [`${b1.ref}_${b1.placa}`]: { 'impronta.pdf': pdfMinimo(`api b1 ${b1.ref}`), 'factura.pdf': pdfMinimo(`api b1f ${b1.ref}`) },
    });
    const sub = await subirArchivo(sa, id, null, 'plantilla.zip', zip, 'application/zip', A);
    expect(sub.status).toBe(202);
    expect(sub.json.archivos.filter((x: any) => x.instanceId === null)).toHaveLength(2);
    expect((await llamar(sa, 'POST', `${RUTA_CD}/lotes/${id}/iniciar`, { tenant: A })).status).toBe(202);
    await esperarEstado(sa, id, ['listo_revision'], A);
    const rev = await llamar<any>(sa, 'GET', `${RUTA_CD}/lotes/${id}/revision`, { tenant: A });
    const todos = rev.json.tramites.flatMap((t: any) => t.archivos);
    const huerfanos = (rev.json.sinAsignar ?? []) as any[];
    const deB = [...todos, ...huerfanos].filter((x: any) => (x.carpeta ?? '').startsWith(b1.ref));
    expect(deB).toHaveLength(2);
    for (const x of deB) {
      expect(x.instanceId).toBeNull();
      expect(x.marcado).toBe(false);
      expect(x.motivoCodigo).toBe('carpeta_no_seleccionada');
      expect(x.motivo ?? '').not.toMatch(/otra compañ|existe|compania b/i);
    }
    expect((await llamar(sa, 'POST', `${RUTA_CD}/lotes/${id}/confirmar`, { tenant: A })).status).toBe(202);
    await esperarEstado(sa, id, ['completado', 'completado_parcial'], A);
    expect(adjuntos(a1.id).map((x) => x.tipo)).toEqual(['impronta']);
    expect(adjuntos(b1.id)).toHaveLength(0);
  });

  test('AC2 Super Admin por API: solo ve lo de la compañía elegida; lo de B es indistinguible de lo que no existe', async ({ mundo, sa, sesion }) => {
    await cancelarLoteActivo(sa, mundo.companias.A);
    const [a1] = await crearBorradores(sa, mundo.companias.A, 1);
    const [b1] = await crearBorradores(sa, mundo.companias.B, 1);
    const inexistente = crypto.randomUUID();

    const sinCompania = await llamar(sa, 'POST', `${RUTA_CD}/faltantes`, { cuerpo: { instanceIds: [a1.id] } });
    expect(sinCompania.status, 'sin compañía elegida no hay universo').toBe(400);
    expect(sinCompania.json.codigo ?? sinCompania.json.error ?? sinCompania.texto).toContain('compania_requerida');

    const f = await llamar(sa, 'POST', `${RUTA_CD}/faltantes`, { cuerpo: { instanceIds: [a1.id, b1.id, inexistente] }, tenant: mundo.companias.A });
    expect(f.status).toBe(200);
    expect(f.json.items.map((i: any) => i.instanceId)).toEqual([a1.id]);
    const nd = f.json.noDisponibles as Array<{ instanceId: string; codigo: string; motivo: string }>;
    const deB = nd.find((n) => n.instanceId === b1.id)!;
    const deInexistente = nd.find((n) => n.instanceId === inexistente)!;
    expect(deB.motivo).toBe(NO_ENCONTRADO);
    expect({ ...deB, instanceId: '' }).toEqual({ ...deInexistente, instanceId: '' });

    const lote = await crearLote(sa, [a1.id, b1.id], 'porTramite', mundo.companias.A);
    expect(lote.status).toBe(201);
    expect(lote.json.lote.totalTramites).toBe(1);
    expect({ ...lote.json.noDisponibles[0], instanceId: '' }).toEqual({ ...deInexistente, instanceId: '' });
    await cancelarLoteActivo(sa, mundo.companias.A);

    // Un Gestor de A tampoco ve lo de B, y el lote de uno no existe para el otro.
    const gA = await sesion('gestorA');
    const gB = await sesion('gestorB');
    await cancelarLoteActivo(gA);
    const propio = await crearLote(gA, [a1.id, b1.id], 'porTramite');
    expect(propio.status).toBe(201);
    expect(propio.json.lote.totalTramites).toBe(1);
    expect(propio.json.noDisponibles[0].motivo).toBe(NO_ENCONTRADO);
    const ajeno = await llamar(gB, 'GET', `${RUTA_CD}/lotes/${propio.json.lote.id}`);
    expect(ajeno.status, 'el lote de A no existe para B (404, nunca 403)').toBe(404);
    await cancelarLoteActivo(gA);
  });
});
