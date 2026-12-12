import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, esperarResultado, esperarRevision, listadoFiltrado, marcar,
  pdf, sinDesborde, soltarEnFila,
} from './ui';
import { adjuntos } from './verificar';
import { cancelarLoteActivo } from './api';

/**
 * AC11 · Responsive: el flujo completo se puede usar a 375, 768 y 1440 px. Corre una vez por cada proyecto (celular-375,
 * tableta-768, escritorio-1440-responsive). En cada paso: sin desborde horizontal de la página y, en celular, los botones de
 * acción con área táctil de al menos 24 px de alto (WCAG 2.5.8, criterio de la épica 14416).
 */
test.describe('AC11 Responsive', () => {
  test('AC11 el flujo completo por trámite es usable en este ancho', async ({ mundo, sa, sesion, paginaComo }, info) => {
    test.setTimeout(300_000);
    const ancho = page0(info.project.use.viewport?.width ?? 1440);
    await cancelarLoteActivo(await sesion('gestorA'));
    const [a, b] = await crearBorradores(sa, mundo.companias.A, 2);
    const page = await paginaComo('gestorA');

    const areaTactil = async (nombre: RegExp | string) => {
      if (ancho > 768) return;
      const boton = page.getByRole('button', { name: nombre }).first();
      await expect(boton).toBeVisible();
      const caja = await boton.boundingBox();
      expect(caja!.height, `área táctil de «${String(nombre)}» a ${ancho}px`).toBeGreaterThanOrEqual(24);
    };

    await test.step('listado y selección', async () => {
      await listadoFiltrado(page, [a.ref, b.ref]);
      await marcar(page, [a.ref, b.ref]);
      await sinDesborde(page);
      await capturar(page, info, `${ancho}-seleccion`);
    });
    await test.step('ventana de carga', async () => {
      await abrirVentanaCarga(page, 2);
      await sinDesborde(page);
      const dlg = page.getByRole('dialog');
      const caja = await dlg.boundingBox();
      expect(caja!.x, 'la ventana no se sale por la izquierda').toBeGreaterThanOrEqual(-1);
      expect(caja!.x + caja!.width, 'la ventana no se sale por la derecha').toBeLessThanOrEqual(ancho + 1);
      for (const t of [a, b]) {
        await soltarEnFila(page, t.ref, [pdf('impronta.pdf', pdfMinimo(`r ${t.ref}`)), pdf('factura.pdf', pdfMinimo(`rf ${t.ref}`))]);
      }
      await capturar(page, info, `${ancho}-ventana`);
      await areaTactil(/Analizar documentos/);
    });
    await test.step('analizar y revisar', async () => {
      await analizar(page);
      await esperarRevision(page);
      await sinDesborde(page);
      await abrirRevision(page);
      await sinDesborde(page);
      await capturar(page, info, `${ancho}-revision`);
      await areaTactil(/Cargar \d+ documentos/);
    });
    await test.step('confirmar y ver el resultado', async () => {
      await confirmarCarga(page);
      await esperarResultado(page);
      await sinDesborde(page);
      await capturar(page, info, `${ancho}-resultado`);
      expect(adjuntos(a.id)).toHaveLength(2);
      expect(adjuntos(b.id)).toHaveLength(2);
    });
  });
});

const page0 = (n: number) => n;
