import { test, expect } from './base';
import { crearBorradores } from './datos';
import { escribirFixture, pdfGrande, pdfMinimo, zipAnidado, zipBomba, zipPorCarpetas, zipSlip } from './fixtures';
import { abrirVentanaCarga, capturar, listadoFiltrado, marcar, pdf, soltarEnFila } from './ui';
import { adjuntos } from './verificar';
import { cancelarLoteActivo, crearLote, llamar, RUTA_CD, subirArchivo } from './api';

/**
 * AC9 · Límites: 101 trámites, un archivo de más de 20 MB y un zip hostil se rechazan con mensajes claros, sin dejar nada
 * cargado y sin pistas técnicas (rutas, nombres de clases, trazas).
 */
test.describe('AC9 Límites', () => {
  test('AC9 101 trámites: el lote se rechaza con «excede_tope_tramites» y no queda nada creado (por API: la ventana no permite pasar de 100)', async ({ sesion }) => {
    // La interfaz no permite marcar más de 100 (el tope se aplica al seleccionar); se prueba el contrato que protege la API.
    const g = await sesion('gestorA');
    await cancelarLoteActivo(g);
    const ids = Array.from({ length: 101 }, () => crypto.randomUUID());
    const r = await crearLote(g, ids, 'porTramite');
    expect(r.status).toBe(400);
    expect(r.texto).toContain('excede_tope_tramites');
    const detalle = JSON.stringify(r.json);
    expect(detalle).not.toMatch(/Exception|StackTrace|at Flit\./);
    expect((await llamar(g, 'GET', `${RUTA_CD}/lotes/activo`)).status, 'no quedó ningún lote creado').toBe(204);
  });

  test('AC9 archivo de más de 20 MB: la ventana lo rechaza con un mensaje claro y el resto sigue; la API también lo rechaza', async ({ mundo, sa, sesion, paginaComo }, info) => {
    test.setTimeout(300_000);
    const g = await sesion('gestorA');
    await cancelarLoteActivo(g);
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const page = await paginaComo('gestorA');
    await listadoFiltrado(page, [a.ref]);
    await marcar(page, [a.ref]);
    await abrirVentanaCarga(page, 1);
    await soltarEnFila(page, a.ref, [pdf('impronta-grande.pdf', pdfGrande(21)), pdf('factura.pdf', pdfMinimo(`ok ${a.ref}`))]);
    await expect(page.getByText(/impronta-grande\.pdf: pesa más de 20 MB/)).toBeVisible();
    await expect(page.getByText('factura.pdf').first()).toBeVisible();
    await capturar(page, info, 'archivo-de-21-mb-rechazado');

    // Misma regla en el servidor (por si alguien salta la interfaz): 413/400 con código estable, sin dejar el archivo.
    const lote = await crearLote(g, [a.id], 'porTramite');
    expect(lote.status).toBe(201);
    const s = await subirArchivo(g, lote.json.lote.id, a.id, 'impronta-grande.pdf', pdfGrande(21));
    expect(s.status).toBeGreaterThanOrEqual(400);
    expect(s.texto).toContain('archivo_muy_grande');
    await cancelarLoteActivo(g);
    expect(adjuntos(a.id)).toHaveLength(0);
  });

  test('AC9 zip hostil (zip-slip, zip dentro de zip, bomba de descompresión, archivo que no es zip): se rechaza o se descarta con mensaje claro', async ({ mundo, sa, sesion }) => {
    test.setTimeout(300_000);
    const g = await sesion('gestorA');
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const nuevoLote = async () => {
      await cancelarLoteActivo(g);
      const l = await crearLote(g, [a.id], 'zip');
      expect(l.status, l.texto).toBe(201);
      return l.json.lote.id as string;
    };
    const dump = (x: { status: number; texto: string }) => `${x.status} ${x.texto.slice(0, 400)}`;

    // 1) zip-slip: ninguna ruta escapa; todas se descartan como «ruta no válida» y nada se escribe fuera.
    let id = await nuevoLote();
    const slip = await subirArchivo(g, id, null, 'slip.zip', zipSlip(), 'application/zip');
    console.log('ZIP-SLIP', dump(slip));
    expect(slip.texto).not.toMatch(/evil\d?\.pdf.*(guardado|ok)/i);
    const slipRechazados = (slip.json?.rechazados ?? []) as Array<{ codigo?: string; motivo?: string }>;
    if (slip.status < 300) {
      expect(slip.json.archivos, 'ningún archivo de ruta insegura se acepta').toHaveLength(0);
      expect(slipRechazados.length).toBeGreaterThan(0);
      for (const r of slipRechazados) expect(r.motivo ?? '').toContain('La ruta del archivo dentro del comprimido no es válida.');
    } else {
      expect(slip.status).toBe(400);
    }

    // 2) zip anidado: no se procesa.
    id = await nuevoLote();
    const nest = await subirArchivo(g, id, null, 'anidado.zip', zipAnidado(), 'application/zip');
    console.log('ZIP-ANIDADO', dump(nest));
    if (nest.status < 300) {
      expect(nest.json.archivos).toHaveLength(0);
      expect(JSON.stringify(nest.json.rechazados)).toContain('Los zip dentro de zip no se procesan.');
    } else {
      expect(nest.status).toBe(400);
    }

    // 3) bomba: unos cientos de KB que declaran 900 MB descomprimidos (el tope del lote es 600 MB).
    id = await nuevoLote();
    const bomba = await subirArchivo(g, id, null, 'bomba.zip', await zipBomba(900), 'application/zip');
    console.log('ZIP-BOMBA', dump(bomba));
    expect(bomba.status).toBeGreaterThanOrEqual(400);
    expect(bomba.texto).toMatch(/zip_excede_descomprimido|excede_tope_total/);
    expect(bomba.texto).not.toMatch(/Exception|StackTrace/);

    // 4) un archivo que se hace pasar por zip.
    id = await nuevoLote();
    const falso = await subirArchivo(g, id, null, 'falso.zip', Buffer.from('esto no es un zip, solo texto'), 'application/zip');
    console.log('ZIP-FALSO', dump(falso));
    expect(falso.status).toBeGreaterThanOrEqual(400);
    expect(falso.texto).toMatch(/zip_invalido|formato_no_admitido/);

    await cancelarLoteActivo(g);
    expect(adjuntos(a.id), 'nada de lo hostil quedó cargado').toHaveLength(0);
  });

  test('AC9 zip hostil desde la ventana: la bomba y el archivo falso se muestran con un mensaje claro', async ({ mundo, sa, sesion, paginaComo }, info) => {
    test.setTimeout(300_000);
    await cancelarLoteActivo(await sesion('gestorA'));
    const [a] = await crearBorradores(sa, mundo.companias.A, 1);
    const page = await paginaComo('gestorA');
    await listadoFiltrado(page, [a.ref]);
    await marcar(page, [a.ref]);
    await abrirVentanaCarga(page, 1);
    await page.getByRole('tab', { name: 'Zip con plantilla' }).click();
    const entrada = page.getByLabel('Elegir el zip de la plantilla');

    await entrada.setInputFiles(escribirFixture('ac9-bomba.zip', await zipBomba(900)));
    await expect(page.getByText('El contenido del zip es demasiado grande. Divídelo en dos y súbelos en dos cargas.')).toBeVisible({ timeout: 90_000 });
    await capturar(page, info, 'zip-bomba');

    await entrada.setInputFiles(escribirFixture('ac9-falso.zip', Buffer.from('no soy un zip')));
    await expect(page.getByText('No pudimos abrir el zip. Genera uno nuevo con la plantilla y súbelo de nuevo.')).toBeVisible({ timeout: 60_000 });
    await capturar(page, info, 'zip-falso');

    await entrada.setInputFiles(escribirFixture('ac9-slip.zip', zipSlip()));
    await expect(page.getByText('No encontramos carpetas con un ID de trámite. Descarga la plantilla y usa sus carpetas.')).toBeVisible({ timeout: 60_000 });
    await capturar(page, info, 'zip-slip');
    expect(adjuntos(a.id)).toHaveLength(0);
    void zipPorCarpetas;
  });
});
