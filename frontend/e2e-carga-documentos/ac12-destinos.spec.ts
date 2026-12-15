/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { decisionPrenda, type Borrador } from './datos';
import { escribirFixture, pdfMinimo, zipPorCarpetas } from './fixtures';
import {
  abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, esperarResultado, esperarRevision, listadoFiltrado, marcar,
  pdf, soltarEnFila,
} from './ui';
import { adjuntos, afirmarGuardadoEnStub, bitacoraDocumentos, tipos } from './verificar';
import { cancelarLoteActivo, llamar, RUTA_CD, type Sesion } from './api';
import { lit, sql } from './db';

/**
 * AC12 · Destino de cada documento: cada archivo termina en SU trámite y en la casilla de SU tipo, también en trámites con
 * transformaciones (simultáneas sobre matrícula/traspaso o como trámite propio) y con prenda decidida. La lista de lo que se
 * sube sale de la propia API de faltantes (lo que la ventana muestra), con el nombre de archivo que sugiere la plantilla.
 */

interface Caso {
  titulo: string;
  tipo: string;
  /** Banderas del formulario (transformaciones simultáneas) que se declaran por la API, como el wizard. */
  banderas?: string[];
  prenda?: 'registrar';
  /** Documentos que el caso DEBE pedir (prueba de que la transformación/prenda se reconoce). */
  debePedir: string[];
}

const CASOS: Caso[] = [
  {
    titulo: 'Matrícula con carrocería, color y combustible',
    tipo: 'MATRICULA_NUEVA',
    banderas: ['cambio_carroceria', 'cambio_color', 'cambio_combustible'],
    debePedir: ['factura_carroceria', 'soporte_cambio_color', 'soporte_conversion_combustible'],
  },
  { titulo: 'Traspaso con cambio de color y prenda', tipo: 'TRASPASO_STANDARD', banderas: ['cambio_color'], prenda: 'registrar', debePedir: ['soporte_cambio_color', 'prenda_registro'] },
  { titulo: 'Cambio de carrocería', tipo: 'CAMBIO_CARROCERIA', debePedir: [] },
  { titulo: 'Cambio de color', tipo: 'CAMBIO_COLOR', debePedir: [] },
  { titulo: 'Conversión de combustible', tipo: 'CONVERSION_COMBUSTIBLE', debePedir: [] },
  { titulo: 'Blindaje', tipo: 'BLINDAJE', debePedir: [] },
  { titulo: 'Matrícula sin transformaciones (control)', tipo: 'MATRICULA_NUEVA', debePedir: [] },
];

const BOLSAS = new Set(['otro', 'otros', 'otro_documento', 'anexos_generales']);

let secuencia = 0;

async function crearBorrador(sa: Sesion, tenantId: string, tipo: string): Promise<Borrador> {
  const r = await llamar<{ id: string; referenceNumber: string }>(sa, 'POST', '/api/v1/tramites/instances', { cuerpo: { procedureTypeCode: tipo }, tenant: tenantId });
  if (r.status !== 201) throw new Error(`crear borrador ${tipo}: HTTP ${r.status} ${r.texto}`);
  secuencia += 1;
  const placa = `D${Date.now().toString(36).toUpperCase().slice(-3)}${String(secuencia).padStart(2, '0')}`.slice(0, 6);
  sql(`UPDATE tramites.procedure_instances SET plate = ${lit(placa)}, vin = ${lit(`E2E${placa}00000000000`.slice(0, 17))}, vendedor_nombre = 'E2E CARGA'
       WHERE id = ${lit(r.json.id)}::uuid;`);
  return { id: r.json.id, ref: r.json.referenceNumber, placa, tenantId };
}

interface Preparado {
  caso: Caso;
  b: Borrador;
  /** docTipo → nombre de archivo sugerido. */
  archivos: Array<{ docTipo: string; nombre: string; tieneOcr: boolean }>;
}

/** Crea los borradores de los casos, declara banderas y prenda, y lee de la API qué documentos piden. */
async function preparar(sa: Sesion, gestor: Sesion, tenantId: string): Promise<Preparado[]> {
  const salida: Preparado[] = [];
  for (const caso of CASOS) {
    const b = await crearBorrador(sa, tenantId, caso.tipo);
    if (caso.banderas?.length) {
      const r = await llamar(sa, 'PATCH', `/api/v1/tramites/instances/${b.id}/field-values`, {
        tenant: tenantId,
        cuerpo: { items: caso.banderas.map((k) => ({ formFieldId: null, fieldKey: k, valueText: 'true', valueJson: null })) },
      });
      expect(r.status, `declarar ${caso.banderas.join(', ')} en ${caso.titulo}: ${r.texto}`).toBeLessThan(300);
    }
    if (caso.prenda) decisionPrenda(b.id, tenantId, caso.prenda);
    salida.push({ caso, b, archivos: [] });
  }

  const f = await llamar<any>(gestor, 'POST', `${RUTA_CD}/faltantes`, { cuerpo: { instanceIds: salida.map((p) => p.b.id) } });
  expect(f.status, f.texto).toBe(200);
  expect(f.json.noDisponibles ?? [], 'ningún trámite debe quedar fuera').toEqual([]);
  for (const p of salida) {
    const item = f.json.items.find((i: any) => i.instanceId === p.b.id);
    expect(item, `faltantes de ${p.caso.titulo}`).toBeTruthy();
    console.log(`[AC12] ${p.b.ref} ${p.caso.titulo} · faltantes: ${JSON.stringify((item.faltantes as any[]).map((x) => [x.docTipo, x.obligatorio, x.origen, x.cargableEnLote, x.motivoNoCargable]))} · ya: ${JSON.stringify(item.yaCargados)}`);
    const cargables = (item.faltantes as any[]).filter((x) => x.cargableEnLote && !BOLSAS.has(x.docTipo));
    const pedidos = cargables.map((x) => x.docTipo);
    for (const d of p.caso.debePedir) expect(pedidos, `${p.caso.titulo} debe pedir ${d}`).toContain(d);
    // Paridad con la ficha del trámite: la carga masiva pide lo mismo que el checklist del trámite (no inventa ni omite).
    const ficha = await llamar<any>(sa, 'GET', `/api/v1/tramites/instances/${p.b.id}/checklist`, { tenant: tenantId });
    expect(ficha.status, ficha.texto).toBe(200);
    const deFicha = (ficha.json.items as any[]).filter((i) => !i.satisfied && i.docTipo && !BOLSAS.has(i.docTipo) && i.docTipo !== 'mandato').map((i) => i.docTipo);
    const todosLote = (item.faltantes as any[]).filter((x) => !BOLSAS.has(x.docTipo)).map((x) => x.docTipo);
    for (const d of deFicha) expect(todosLote, `${p.caso.titulo}: la ficha pide ${d} y la carga masiva también debe pedirlo`).toContain(d);
    console.log(`[AC12] ${p.b.ref} ${p.caso.titulo} · ficha del trámite: ${JSON.stringify(deFicha)}`);
    p.archivos = cargables.map((x) => ({ docTipo: x.docTipo, nombre: x.sugerenciaNombreArchivo || `${x.docTipo}.pdf`, tieneOcr: !!x.tieneOcr }));
    // Visible en el reporte: qué pidió cada caso y con qué nombre se sube.
    console.log(`[AC12] ${p.b.ref} ${p.caso.titulo}: ${p.archivos.map((a) => `${a.docTipo}${a.tieneOcr ? '' : ' (sin OCR)'} ← ${a.nombre}`).join(' | ')}`);
  }
  return salida;
}

/** Antes de confirmar: cada archivo está en el trámite donde se soltó, con su tipo y marcado. */
async function afirmarRevision(gestor: Sesion, preparados: Preparado[]) {
  const activo = await llamar<any>(gestor, 'GET', `${RUTA_CD}/lotes/activo`);
  expect(activo.status, activo.texto).toBe(200);
  const rev = await llamar<any>(gestor, 'GET', `${RUTA_CD}/lotes/${activo.json.id}/revision`);
  expect(rev.status, rev.texto).toBe(200);
  expect(rev.json.sinAsignar, 'ningún archivo sin trámite').toEqual([]);
  for (const p of preparados) {
    const grupo = rev.json.tramites.find((t: any) => t.instanceId === p.b.id);
    expect(grupo, `grupo de ${p.b.ref}`).toBeTruthy();
    const vistos = (grupo.archivos as any[]).map((a) => ({ docTipo: a.docTipo, instanceId: a.instanceId, marcado: a.marcado, motivo: a.motivoCodigo, nombre: a.nombre }));
    for (const a of vistos) {
      expect(a.instanceId, `${a.nombre} debe quedar en ${p.b.ref}`).toBe(p.b.id);
      expect(a.motivo, `${a.nombre} en ${p.b.ref} no debe traer dudas`).toBeNull();
      expect(a.marcado, `${a.nombre} en ${p.b.ref} debe venir marcado`).toBe(true);
    }
    expect(vistos.map((a) => a.docTipo).sort(), `tipos propuestos en ${p.b.ref} (${p.caso.titulo})`).toEqual(p.archivos.map((a) => a.docTipo).sort());
  }
}

/** Después de confirmar: en la base, cada trámite tiene EXACTAMENTE sus documentos (nada de otro trámite), en el stub. */
async function afirmarDestinos(preparados: Preparado[]) {
  for (const p of preparados) {
    const lista = adjuntos(p.b.id);
    expect(tipos(lista), `adjuntos de ${p.b.ref} (${p.caso.titulo})`).toEqual(p.archivos.map((a) => a.docTipo).sort());
    for (const a of lista) {
      const esperado = p.archivos.find((x) => x.docTipo === a.tipo);
      expect(a.filename, `archivo guardado como ${a.tipo} en ${p.b.ref}`).toBe(esperado?.nombre);
      // Con lectura automática el veredicto es «verified»; los tipos sin lectura (p. ej. soportes de transformación) quedan «skipped».
      expect(a.ocrStatus, `veredicto OCR de ${a.filename} (tieneOcr=${esperado?.tieneOcr})`).toBe(esperado?.tieneOcr ? 'verified' : 'skipped');
    }
    expect(bitacoraDocumentos(p.b.id)).toHaveLength(p.archivos.length);
    await afirmarGuardadoEnStub(lista);
  }
}

test.describe('AC12 Destino de los documentos con transformaciones', () => {
  test.setTimeout(600_000);

  test('AC12 POR TRÁMITE: cada documento va a su trámite y a su casilla (transformaciones, blindaje, prenda)', async ({ mundo, sa, sesion, paginaComo }, info) => {
    const gestor = await sesion('gestorA');
    await cancelarLoteActivo(gestor);
    const preparados = (await preparar(sa, gestor, mundo.companias.A)).filter((p) => p.archivos.length > 0);
    const refs = preparados.map((p) => p.b.ref);
    const total = preparados.reduce((n, p) => n + p.archivos.length, 0);
    const page = await paginaComo('gestorA');

    await test.step('marcar los trámites y abrir «Cargar documentos»', async () => {
      await listadoFiltrado(page, refs);
      await marcar(page, refs);
      await abrirVentanaCarga(page, refs.length);
      await capturar(page, info, 'ventana-que-falta');
    });
    await test.step('soltar en cada fila los documentos que pide', async () => {
      for (const p of preparados) {
        await soltarEnFila(page, p.b.ref, p.archivos.map((a) => pdf(a.nombre, pdfMinimo(`${a.docTipo} ${p.b.ref}`))));
      }
      await expect(page.getByText(`${total} archivos listos para analizar.`)).toBeVisible();
      await capturar(page, info, 'archivos-en-filas');
    });
    await test.step('analizar y revisar: cada archivo en su trámite, con su tipo y marcado', async () => {
      await analizar(page);
      await esperarRevision(page);
      await afirmarRevision(gestor, preparados);
      await abrirRevision(page);
      await capturar(page, info, 'revision');
    });
    await test.step('confirmar y verificar en la base el destino de cada documento', async () => {
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado');
      await afirmarDestinos(preparados);
    });
  });

  test('AC12 POR ZIP: la carpeta de cada trámite lleva sus documentos a su trámite y casilla', async ({ mundo, sa, sesion, paginaComo }, info) => {
    const gestor = await sesion('gestorA');
    await cancelarLoteActivo(gestor);
    const preparados = (await preparar(sa, gestor, mundo.companias.A)).filter((p) => p.archivos.length > 0);
    const refs = preparados.map((p) => p.b.ref);
    const carpetas: Record<string, Record<string, Buffer>> = {};
    for (const p of preparados) {
      carpetas[`${p.b.ref}_${p.b.placa}`] = Object.fromEntries(p.archivos.map((a) => [a.nombre, pdfMinimo(`zip ${a.docTipo} ${p.b.ref}`)]));
    }
    const rutaZip = escribirFixture('ac12-transformaciones.zip', zipPorCarpetas(carpetas));
    const page = await paginaComo('gestorA');

    await test.step('subir el zip por la pestaña «Zip con plantilla»', async () => {
      await listadoFiltrado(page, refs);
      await marcar(page, refs);
      await abrirVentanaCarga(page, refs.length);
      await page.getByRole('tab', { name: 'Zip con plantilla' }).click();
      await page.getByLabel('Elegir el zip de la plantilla').setInputFiles(rutaZip);
      await expect(page.getByText('Zip listo para analizar.')).toBeVisible({ timeout: 120_000 });
      await analizar(page);
      await esperarRevision(page);
    });
    await test.step('revisar: cada archivo en su trámite, con su tipo y marcado', async () => {
      await afirmarRevision(gestor, preparados);
      await abrirRevision(page);
      await capturar(page, info, 'revision-zip');
    });
    await test.step('confirmar y verificar en la base el destino de cada documento', async () => {
      await confirmarCarga(page);
      await esperarResultado(page);
      await capturar(page, info, 'resultado-zip');
      await afirmarDestinos(preparados);
    });
  });
});
