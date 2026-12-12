/* eslint-disable @typescript-eslint/no-explicit-any -- respuestas JSON de la API en pruebas: se afirman por forma, sin tipar cada contrato */
import { test, expect } from './base';
import { crearBorradores, enviarAlOtEnSubsanacion } from './datos';
import { pdfMinimo } from './fixtures';
import { adjuntos } from './verificar';
import { CUENTAS } from './entorno';
import { abrirRevision, abrirVentanaCarga, analizar, capturar, confirmarCarga, entrar, esperarResultado, esperarRevision, pdf, soltarEnFila } from './ui';
import { cancelarLoteActivo, crearLote, esperarEstado, llamar, RUTA_CD, subirArchivo } from './api';

const NO_ENCONTRADO = 'No encontramos este trámite entre los seleccionados.';

/**
 * AC3 · OT con alcance de clientes: el OT tiene alcance a los clientes X (compañía A) e Y (cliente C), no a Z (compañía B).
 * Solo ve y carga trámites de X e Y.
 *
 * Se verifica por API con el token del OT: el listado de Trámites (donde vive el botón «Cargar documentos») no está disponible
 * para un usuario OT (su sesión lo redirige a su propia bandeja), así que no hay entrada de UI para este rol.
 */
test.describe('AC3 OT con alcance de clientes', () => {
  test('AC3 OT: solo ve y carga trámites de X e Y; el de Z es indistinguible de uno inexistente', async ({ mundo, sa, sesion }) => {
    const ot = await sesion('otXY');
    await cancelarLoteActivo(ot);
    const [x] = await crearBorradores(sa, mundo.companias.A, 1);
    const [y] = await crearBorradores(sa, mundo.companias.C, 1);
    const [z] = await crearBorradores(sa, mundo.companias.B, 1);
    // Los trámites que el OT puede cargar son los de su bandeja en subsanación (rechazados con subsanación activa).
    enviarAlOtEnSubsanacion([x.id, y.id, z.id], mundo.ot.officeId);
    const inexistente = crypto.randomUUID();

    const lote = await crearLote(ot, [x.id, y.id, z.id, inexistente], 'porTramite');
    expect(lote.status, lote.texto).toBe(201);
    expect(lote.json.lote.totalTramites, 'solo X e Y entran al lote').toBe(2);
    const nd = lote.json.noDisponibles as Array<{ instanceId: string; codigo: string; motivo: string }>;
    const deZ = nd.find((n) => n.instanceId === z.id)!;
    const deNada = nd.find((n) => n.instanceId === inexistente)!;
    expect(deZ.motivo).toBe(NO_ENCONTRADO);
    expect({ ...deZ, instanceId: '' }).toEqual({ ...deNada, instanceId: '' });
    const id = lote.json.lote.id as string;

    // Un archivo para Z no se acepta (no es del lote) y no revela nada.
    const aZ = await subirArchivo(ot, id, z.id, 'impronta.pdf', pdfMinimo(`ot z ${z.ref}`));
    expect(aZ.status).toBeGreaterThanOrEqual(400);
    expect(aZ.texto.toLowerCase()).not.toMatch(/otra compañ|compania b/);

    for (const t of [x, y]) {
      const r = await subirArchivo(ot, id, t.id, 'impronta.pdf', pdfMinimo(`ot ${t.ref}`));
      expect(r.status, r.texto).toBe(202);
    }
    expect((await llamar(ot, 'POST', `${RUTA_CD}/lotes/${id}/iniciar`)).status).toBe(202);
    await esperarEstado(ot, id, ['listo_revision']);
    const rev = await llamar<any>(ot, 'GET', `${RUTA_CD}/lotes/${id}/revision`);
    expect(rev.json.tramites.map((t: any) => t.instanceId).sort()).toEqual([x.id, y.id].sort());
    expect(JSON.stringify(rev.json)).not.toContain(z.id);

    // El lote del OT no existe para otra persona.
    const gestorA = await sesion('gestorA');
    expect((await llamar(gestorA, 'GET', `${RUTA_CD}/lotes/${id}`)).status).toBe(404);

    expect((await llamar(ot, 'POST', `${RUTA_CD}/lotes/${id}/confirmar`)).status).toBe(202);
    await esperarEstado(ot, id, ['completado', 'completado_parcial']);
    expect(adjuntos(x.id).map((a) => a.tipo)).toEqual(['impronta']);
    expect(adjuntos(y.id).map((a) => a.tipo)).toEqual(['impronta']);
    expect(adjuntos(z.id)).toHaveLength(0);
  });

  test('AC3 OT (UI): entra a su bandeja, marca trámites de X e Y y carga por trámite; el cliente Z no aparece', async ({ mundo, sa, sesion, browser }, info) => {
    const ot = await sesion('otXY');
    await cancelarLoteActivo(ot);
    const [x] = await crearBorradores(sa, mundo.companias.A, 1);
    const [y] = await crearBorradores(sa, mundo.companias.C, 1);
    const [z] = await crearBorradores(sa, mundo.companias.B, 1);
    enviarAlOtEnSubsanacion([x.id, y.id, z.id], mundo.ot.officeId);

    const ctx = await browser.newContext();
    const page = await ctx.newPage();
    try {
      await test.step('entrar a la bandeja del OT (Rechazados) y buscar los tres trámites', async () => {
        await entrar(page, CUENTAS.otXY);
        await page.goto(`/admin/transit-offices/${mundo.ot.officeId}/client-procedures?status=rechazado`, { waitUntil: 'networkidle', timeout: 180_000 });
        const caja = page.getByPlaceholder(/Radicado, placa o VIN/i);
        await caja.fill([x.ref, y.ref, z.ref].join(','));
        await caja.press('Enter');
        for (const t of [x, y]) {
          await expect(page.getByRole('checkbox', { name: `Seleccionar el trámite ${t.ref}` })).toBeVisible({ timeout: 60_000 });
        }
        // El cliente Z está fuera del alcance: su trámite no aparece en la bandeja.
        await expect(page.getByRole('checkbox', { name: `Seleccionar el trámite ${z.ref}` })).toHaveCount(0);
        await page.waitForLoadState('networkidle');
      });
      await test.step('marcar X e Y y abrir «Cargar documentos»', async () => {
        for (const [i, t] of [x, y].entries()) {
          const casilla = page.getByRole('checkbox', { name: `Seleccionar el trámite ${t.ref}` });
          await page.waitForTimeout(400);
          await casilla.evaluate((el) => el.scrollIntoView({ block: 'center' }));
          await casilla.click();
          await expect(casilla).toBeChecked();
          await expect(page.getByText(new RegExp(`${i + 1}\\s+trámites?\\s+seleccionados?`))).toBeVisible();
        }
        await capturar(page, info, 'bandeja-ot-seleccion');
        await abrirVentanaCarga(page, 2);
        await capturar(page, info, 'ventana-ot');
      });
      await test.step('soltar un documento por trámite, analizar, revisar y confirmar', async () => {
        for (const t of [x, y]) await soltarEnFila(page, t.ref, [pdf('impronta.pdf', pdfMinimo(`ot ui ${t.ref}`))]);
        await analizar(page);
        await esperarRevision(page);
        await abrirRevision(page);
        await confirmarCarga(page);
        await esperarResultado(page);
        await capturar(page, info, 'resultado-ot');
      });
      await test.step('verificar en la base: X e Y con su impronta; Z intacto', async () => {
        expect(adjuntos(x.id).map((a) => a.tipo)).toEqual(['impronta']);
        expect(adjuntos(y.id).map((a) => a.tipo)).toEqual(['impronta']);
        expect(adjuntos(z.id)).toHaveLength(0);
      });
    } finally {
      await ctx.close();
    }
  });

  test('AC3 OT: los faltantes de la ventana también respetan el alcance (X e Y sí, Z no) (D2 corregido: /faltantes arma el principal del OT)', async ({ mundo, sa, sesion }, info) => {
    const ot = await sesion('otXY');
    const [x] = await crearBorradores(sa, mundo.companias.A, 1);
    const [z] = await crearBorradores(sa, mundo.companias.B, 1);
    enviarAlOtEnSubsanacion([x.id, z.id], mundo.ot.officeId);
    const f = await llamar<any>(ot, 'POST', `${RUTA_CD}/faltantes`, { cuerpo: { instanceIds: [x.id, z.id] } });
    expect(f.status).toBe(200);
    expect(f.json.items.map((i: any) => i.instanceId), 'X debe tener faltantes calculados para el OT').toEqual([x.id]);
    expect(f.json.noDisponibles.map((n: any) => n.instanceId)).toEqual([z.id]);
  });
});
