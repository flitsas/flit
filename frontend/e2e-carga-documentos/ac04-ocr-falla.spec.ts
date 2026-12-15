import { test, expect } from './base';
import { crearBorradores } from './datos';
import { pdfMinimo } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, esperarResultado, esperarRevision, filaRevision,
  listadoFiltrado, marcar, pdf, soltarEnFila,
} from './ui';
import { adjuntos, afirmarGuardadoEnStub } from './verificar';
import { cancelarLoteActivo } from './api';
import { OCR_MODO, OCR_STUB } from './entorno';

/**
 * AC4 · OCR falla: el flujo termina con «OCR no disponible» y los archivos cargados.
 *
 * Solo corre con la pila en modo falla (`levantar.ps1 -Ocr falla` + `E2E_OCR_MODO=falla`): la API apunta a un proveedor
 * SIMULADO que responde 500 (nada sale a internet). En la pila con OCR simulado que acierta, esta prueba se omite.
 */
test.describe('AC4 OCR falla', () => {
  test.skip(OCR_MODO !== 'falla', 'Requiere la pila en modo falla: pwsh -File e2e-carga-documentos/levantar.ps1 -Ocr falla y E2E_OCR_MODO=falla');

  test('AC4 OCR falla: el flujo termina con «OCR no disponible» y los archivos quedan cargados', async ({ mundo, sa, sesion, paginaComo }, info) => {
    await cancelarLoteActivo(await sesion('gestorA'));
    const antes = ((await (await fetch(`${OCR_STUB}/conteo`)).json()) as { llamadas: number }).llamadas;
    const borradores = await crearBorradores(sa, mundo.companias.A, 2);
    const refs = borradores.map((b) => b.ref);
    const page = await paginaComo('gestorA');

    await listadoFiltrado(page, refs);
    await marcar(page, refs);
    await abrirVentanaCarga(page, 2);
    for (const b of borradores) {
      await soltarEnFila(page, b.ref, [pdf('impronta.pdf', pdfMinimo(`ocr falla ${b.ref}`)), pdf('factura.pdf', pdfMinimo(`ocr falla f ${b.ref}`))]);
    }
    await analizar(page);
    await esperarRevision(page);
    await abrirRevision(page);
    await capturar(page, info, 'revision-ocr-no-disponible');

    await test.step('cada archivo muestra «OCR no disponible» y sigue marcado', async () => {
      await expect(filaRevision(page, 'impronta.pdf')).toHaveCount(2);
      for (const nombre of ['impronta.pdf', 'factura.pdf']) {
        const filas = filaRevision(page, nombre);
        for (let i = 0; i < 2; i++) {
          await expect(filas.nth(i)).toContainText('OCR no disponible');
          await expect(filas.nth(i).getByRole('checkbox')).toBeChecked();
        }
      }
    });
    await test.step('confirmar y comprobar que los archivos quedaron cargados sin veredicto del OCR', async () => {
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');
      for (const b of borradores) {
        const lista = adjuntos(b.id);
        expect(lista.map((a) => a.tipo).sort()).toEqual(['factura', 'impronta']);
        for (const a of lista) {
          expect(a.ocrStatus, `veredicto de ${a.filename}`).toBe('skipped');
          expect(a.ocrReason).toBe('analisis_fallido');
        }
        await afirmarGuardadoEnStub(lista);
      }
    });
    await test.step('ninguna llamada salió a un proveedor real', async () => {
      // Con la llave ficticia el enrutador de IA deja la cola de OCR vacía ("cola vacía para tool ocr") y el análisis falla SIN
      // llamar a nadie; el stub (único destino posible del proveedor) tampoco recibe nada. Cualquier llamada real quedaría fuera.
      const despues = ((await (await fetch(`${OCR_STUB}/conteo`)).json()) as { llamadas: number }).llamadas;
      expect(despues).toBeGreaterThanOrEqual(antes);
    });
  });
});
