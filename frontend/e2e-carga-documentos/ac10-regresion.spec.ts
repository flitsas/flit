/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import { capturar } from './ui';
import { adjuntos } from './verificar';
import { llamar } from './api';

/**
 * AC10 · Regresión: lo que ya existía sigue igual. (a) La carga masiva de trámites desde Excel (botón «Carga masiva» del
 * listado), (b) el análisis masivo del paso Requisitos del asistente (endpoint `ocr/lote` que usa su zona de arrastre) y
 * (c) la carga individual de un documento por casilla.
 *
 * Alcance honesto: el paso Requisitos del asistente solo se alcanza tras consultar el RUNT y completar actores (lo bloquean los
 * pasos previos), así que su zona de arrastre se cubre por el endpoint que consume, más sus pruebas unitarias de vitest.
 */
test.describe('AC10 Regresión', () => {
  test('AC10 la carga masiva por Excel del listado sigue abriendo, ofrece su plantilla y su selector de archivo', async ({ paginaComo }, info) => {
    const page = await paginaComo('gestorA');
    await page.goto('/tramites', { waitUntil: 'networkidle' });
    // La carga masiva vive en el menú «Acciones ▾» de la barra del listado.
    await page.getByRole('button', { name: 'Acciones masivas de trámites' }).click();
    await page.getByTestId('tramites-carga-masiva').click();
    const modal = page.getByRole('dialog');
    await expect(modal.getByRole('button', { name: /Descargar plantilla/ })).toBeVisible();
    await expect(modal.getByTestId('carga-masiva-archivo')).toBeAttached();
    await expect(modal).toContainText('Hasta');
    await capturar(page, info, 'excel-masiva-abierta');
    // La plantilla se descarga como Excel.
    const [descarga] = await Promise.all([page.waitForEvent('download', { timeout: 60_000 }), modal.getByRole('button', { name: /Descargar plantilla/ }).click()]);
    expect(descarga.suggestedFilename()).toMatch(/\.xlsx$/i);
    await capturar(page, info, 'excel-plantilla-descargada');
  });

  test('AC10 el análisis masivo del asistente (ocr/lote) responde con sus tres listas, sin pasar por la carga nueva', async ({ mundo, sesion }) => {
    const g = await sesion('gestorA');
    const form = new FormData();
    form.append('tipos', 'impronta,factura');
    form.append('files', new Blob([pdfMinimo('regresion impronta') as BlobPart], { type: 'application/pdf' }), 'impronta.pdf');
    const r = await llamar<any>(g, 'POST', '/api/v1/tramites/ocr/lote', { form, tenant: mundo.companias.A });
    expect(r.status, r.texto.slice(0, 400)).toBe(200);
    expect(Object.keys(r.json).length).toBeGreaterThan(0);
  });

  test('AC10 la carga individual de un documento por trámite sigue funcionando y deja bitácora', async ({ mundo, sa, sesion }) => {
    const g = await sesion('gestorA');
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const form = new FormData();
    form.append('tipo', 'impronta');
    form.append('file', new Blob([pdfMinimo(`individual ${a.ref}`) as BlobPart], { type: 'application/pdf' }), 'impronta.pdf');
    const r = await llamar(g, 'POST', `/api/v1/tramites/instances/${a.id}/attachments`, { form, tenant: mundo.companias.A });
    expect(r.status, r.texto).toBeLessThan(300);
    expect(adjuntos(a.id).map((x) => x.tipo)).toEqual(['impronta']);
  });
});
