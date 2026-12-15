import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, esperarResultado, esperarRevision, filaRevision,
  listadoFiltrado, marcar, pdf, soltarEnFila,
} from './ui';
import { adjuntos } from './verificar';
import { cancelarLoteActivo, crearLote, fijarOcr } from './api';
import { OCR_MODO, OCR_STUB } from './entorno';

/**
 * AC5 · OCR apagado: el flujo termina sin llamadas al OCR y con tipos por nombre o selector.
 *
 * El interruptor es global (Plataforma): la prueba lo apaga con motivo y SIEMPRE lo vuelve a encender al terminar. En la pila
 * en modo falla además se prueba que el OCR simulado NO recibió ni una llamada; en la pila con OCR simulado que acierta, lo que
 * se prueba es que ningún archivo lleva veredicto de OCR.
 */
test.describe('AC5 OCR apagado', () => {
  test('AC5 OCR apagado: sin lectura OCR, tipos por nombre o por selector, y todo queda cargado', async ({ mundo, sa, sesion, paginaComo }, info) => {
    test.setTimeout(300_000);
    await cancelarLoteActivo(await sesion('gestorA'));
    const llamadasStub = async () =>
      OCR_MODO === 'falla' ? ((await (await fetch(`${OCR_STUB}/conteo`)).json()) as { llamadas: number }).llamadas : 0;
    const antes = await llamadasStub();
    const [b] = await crearBorradores(sa, mundo.companias.A, 1);
    await fijarOcr(sa, false, 'E2E carga documentos: prueba de OCR apagado');
    try {
      // El interruptor tiene una caché corta en la API: se espera a que un lote nuevo ya nazca con el OCR apagado.
      const g = await sesion('gestorA');
      const limite = Date.now() + 60_000;
      for (;;) {
        const l = await crearLote(g, [b.id], 'porTramite');
        await cancelarLoteActivo(g);
        if (l.json?.lote?.ocrHabilitado === false) break;
        if (Date.now() > limite) throw new Error('El OCR no quedó apagado en la API a tiempo');
        await new Promise((r) => setTimeout(r, 2000));
      }
      const page = await paginaComo('gestorA');
      await listadoFiltrado(page, [b.ref]);
      await marcar(page, [b.ref]);
      await abrirVentanaCarga(page, 1);
      // factura por nombre; «escaneo-17.pdf» no dice su tipo: se asigna con el selector en la revisión.
      await soltarEnFila(page, b.ref, [pdf('factura.pdf', pdfMinimo(`apagado f ${b.ref}`)), pdf('escaneo-17.pdf', pdfMinimo(`apagado e ${b.ref}`))]);
      await analizar(page);
      await esperarRevision(page);
      await abrirRevision(page);
      await expect(page.getByText('La lectura OCR está apagada en la configuración')).toBeVisible();
      await capturar(page, info, 'revision-ocr-apagado');

      await expect(filaRevision(page, 'factura.pdf')).toContainText('OCR apagado');
      await expect(filaRevision(page, 'factura.pdf')).toContainText('Tipo: Factura de Venta');
      const sinTipo = filaRevision(page, 'escaneo-17.pdf');
      await expect(sinTipo).toContainText('Sin tipo asignado');
      await sinTipo.getByLabel('Elegir tipo para escaneo-17.pdf').selectOption({ label: 'Improntas' });
      await expect(sinTipo).toContainText('Tipo: Improntas');
      await expect(sinTipo.getByRole('checkbox')).toBeChecked();
      await capturar(page, info, 'tipo-por-selector');

      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');

      const lista = adjuntos(b.id);
      expect(lista.map((a) => a.tipo).sort()).toEqual(['factura', 'impronta']);
      for (const a of lista) expect(a.ocrStatus, `OCR omitido (sin veredicto) en ${a.filename}`).toBe('skipped');
      expect(await llamadasStub(), 'el OCR no recibió ninguna llamada').toBe(antes);
    } finally {
      await fijarOcr(sa, true, 'E2E carga documentos: se restablece el OCR');
    }
  });
});
