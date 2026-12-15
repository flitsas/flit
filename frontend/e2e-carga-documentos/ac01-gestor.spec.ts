import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo, zipPorCarpetas, escribirFixture } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, esperarResultado, esperarRevision, filaRevision,
  listadoFiltrado, marcar, pdf, soltarEnFila,
} from './ui';
import { adjuntos, afirmarGuardadoEnStub, bitacoraDocumentos, tipos } from './verificar';
import { cancelarLoteActivo } from './api';

/**
 * AC1 · Gestor: un Gestor de la compañía A con 3 borradores completa el flujo, por trámite y por zip. Los documentos quedan
 * en sus trámites con bitácora y veredicto OCR.
 */
test.describe('AC1 Gestor', () => {
  test('AC1 Gestor completa el flujo POR TRÁMITE con 3 borradores', async ({ mundo, sa, sesion, paginaComo }, info) => {
    const gestor = await sesion('gestorA');
    await cancelarLoteActivo(gestor);
    const borradores = await crearBorradores(sa, mundo.companias.A, 3);
    const refs = borradores.map((b) => b.ref);
    const page = await paginaComo('gestorA');

    await test.step('marcar los 3 y abrir «Cargar documentos»', async () => {
      await listadoFiltrado(page, refs);
      await marcar(page, refs);
      await capturar(page, info, 'seleccion-y-barra');
      await abrirVentanaCarga(page, 3);
      await capturar(page, info, 'ventana-por-tramite');
    });
    await test.step('soltar impronta y factura en cada fila', async () => {
      for (const b of borradores) {
        await soltarEnFila(page, b.ref, [pdf('impronta.pdf', pdfMinimo(`impronta ${b.ref}`)), pdf('factura.pdf', pdfMinimo(`factura ${b.ref}`))]);
      }
      await expect(page.getByText('6 archivos listos para analizar.')).toBeVisible();
      await capturar(page, info, 'archivos-en-filas');
    });
    await test.step('analizar y esperar la revisión en segundo plano', async () => {
      await analizar(page);
      await esperarRevision(page);
      await capturar(page, info, 'tarjeta-lista-para-revisar');
    });
    await test.step('revisar: los 6 documentos vienen marcados', async () => {
      await abrirRevision(page);
      await expect(page.getByTestId('revision-contador')).toContainText('6');
      await expect(filaRevision(page, 'impronta.pdf')).toHaveCount(3);
      await capturar(page, info, 'revision');
    });
    await test.step('confirmar y ver el resultado', async () => {
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');
    });
    await test.step('verificar en la base: adjuntos, veredicto OCR y bitácora; objetos solo en el stub', async () => {
      for (const b of borradores) {
        const lista = adjuntos(b.id);
        expect(tipos(lista)).toEqual(['factura', 'impronta']);
        for (const a of lista) expect(a.ocrStatus, `veredicto OCR de ${a.filename}`).toBe('verified');
        const bit = bitacoraDocumentos(b.id);
        expect(bit.some((t) => t.includes('Cargado · impronta · impronta.pdf'))).toBe(true);
        expect(bit.some((t) => t.includes('Cargado · factura · factura.pdf'))).toBe(true);
        await afirmarGuardadoEnStub(lista);
      }
    });
  });

  test('AC1 Gestor completa el flujo POR ZIP con 3 borradores', async ({ mundo, sa, sesion, paginaComo }, info) => {
    const gestor = await sesion('gestorA');
    await cancelarLoteActivo(gestor);
    const borradores = await crearBorradores(sa, mundo.companias.A, 3);
    const refs = borradores.map((b) => b.ref);
    const carpetas: Record<string, Record<string, Buffer>> = {};
    for (const b of borradores) {
      carpetas[`${b.ref}_${b.placa}`] = {
        'impronta.pdf': pdfMinimo(`zip impronta ${b.ref}`),
        'factura.pdf': pdfMinimo(`zip factura ${b.ref}`),
        'aduana.pdf': pdfMinimo(`zip aduana ${b.ref}`),
      };
    }
    const rutaZip = escribirFixture('ac1-tres-carpetas.zip', zipPorCarpetas(carpetas));
    const page = await paginaComo('gestorA');

    await test.step('abrir la ventana y la pestaña «Zip con plantilla»', async () => {
      await listadoFiltrado(page, refs);
      await marcar(page, refs);
      await abrirVentanaCarga(page, 3);
      await page.getByRole('tab', { name: 'Zip con plantilla' }).click();
      await capturar(page, info, 'pestana-zip');
    });
    await test.step('descargar la plantilla: trae una carpeta por trámite', async () => {
      const [descarga] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: /Descargar plantilla/ }).click()]);
      expect(descarga.suggestedFilename()).toMatch(/\.zip$/i);
      await capturar(page, info, 'plantilla-descargada');
    });
    await test.step('subir el zip armado y analizar', async () => {
      await page.getByLabel('Elegir el zip de la plantilla').setInputFiles(rutaZip);
      await expect(page.getByText('Zip listo para analizar.')).toBeVisible({ timeout: 120_000 });
      await capturar(page, info, 'zip-subido');
      await analizar(page);
      await esperarRevision(page);
    });
    await test.step('revisar y confirmar', async () => {
      await abrirRevision(page);
      await expect(page.getByTestId('revision-contador')).toContainText('9');
      await capturar(page, info, 'revision');
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');
    });
    await test.step('verificar adjuntos, veredicto OCR y bitácora', async () => {
      for (const b of borradores) {
        const lista = adjuntos(b.id);
        expect(tipos(lista)).toEqual(['aduana', 'factura', 'impronta']);
        for (const a of lista) expect(a.ocrStatus).toBe('verified');
        expect(bitacoraDocumentos(b.id)).toHaveLength(3);
        await afirmarGuardadoEnStub(lista);
      }
    });
  });
});
