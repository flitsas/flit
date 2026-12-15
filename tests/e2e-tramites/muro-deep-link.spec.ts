import { expect, test, type Page } from "@playwright/test";
import {
  DATOS,
  GESTOR,
  MuroSimulado,
  OT,
  SA,
  SECCION,
  abrirComo,
  barra,
  exigir,
  exigirDatos,
  mensaje,
  pestana,
  tarjeta,
  urlGestor,
  urlOperacion,
  urlOt,
} from "./muro-comun";

/**
 * MURO SIMULADO (page.route). HU #15076 (A5), #15077 (A6), #15081 (B4) y #15082 (B5): «Enlace del correo abre la pestaña del
 * hilo». Spec-ui A-23 a A-26; contrato §5.
 *
 * - `?hilo=<HiloId>` válido para el actor: selecciona esa pestaña, pide ese hilo primero, desplaza la sección a la vista y
 *   pone el foco en la pestaña (A-24).
 * - `hilo` inválido o de un hilo que el actor no ve (gestor + organismo-plataforma, OT + gestor-plataforma): se ignora en
 *   silencio, abre la pestaña por defecto y no hay petición a ese hilo (A-25, G3/G5).
 * - Cambiar de pestaña a mano no reescribe la URL (A-26).
 *
 * Necesita: GESTOR, OT, SA; E2E_MURO_TRAMITE_ID, E2E_MURO_OT_ID y E2E_MURO_TENANT_ID.
 */

async function comprobarSeleccion(page: Page, seccion: ReturnType<typeof SECCION.gestor>, rotulo: string) {
  const card = tarjeta(seccion);
  await expect(barra(card)).toBeVisible();
  await expect(pestana(card, rotulo)).toHaveAttribute("aria-selected", "true");
  await expect(pestana(card, rotulo)).toBeFocused();
  await expect(seccion).toBeInViewport();
}

test.describe("Muro — deep link ?hilo=", () => {
  test.beforeEach(() => exigirDatos("tramite"));

  test("QA_TC06 gestor: ?hilo=gestor-plataforma abre «Plataforma» con foco y a la vista", async ({ browser }) => {
    exigir(GESTOR);
    const muro = new MuroSimulado({
      familia: "gestor",
      tramite: DATOS.tramite!,
      mensajes: { "gestor-plataforma": [mensaje("gestor-plataforma", "SUPER_ADMIN", "Mensaje de ejemplo de la plataforma")] },
    });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!, "gestor-plataforma"));

    await comprobarSeleccion(page, SECCION.gestor(page), "Plataforma");
    await expect(tarjeta(SECCION.gestor(page)).getByText("Mensaje de ejemplo de la plataforma")).toBeVisible();
    expect(muro.hilosPedidos[0], "el hilo del enlace se pide primero").toBe("gestor-plataforma");
    expect(muro.hilosPedidos, "la pestaña por defecto no se pide si el enlace eligió otra").not.toContain("gestor-organismo");

    // A-26: cambiar a mano no reescribe la URL.
    const antes = page.url();
    await pestana(tarjeta(SECCION.gestor(page)), "Organismo").click();
    await expect(pestana(tarjeta(SECCION.gestor(page)), "Organismo")).toHaveAttribute("aria-selected", "true");
    expect(page.url()).toBe(antes);
    expect(muro.prohibidas).toEqual([]);
    await context.close();
  });

  test("QA_TC07 gestor: ?hilo=organismo-plataforma se ignora en silencio y abre «Organismo» (A-25, G3)", async ({ browser }) => {
    exigir(GESTOR);
    const muro = new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite! });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!, "organismo-plataforma"));

    const card = tarjeta(SECCION.gestor(page));
    await expect(barra(card)).toBeVisible();
    await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
    await expect(card.getByText(/organismo-plataforma|no existe|no tienes acceso/i)).toHaveCount(0);
    expect(muro.hilosPedidos).toEqual(["gestor-organismo"]);
    expect(muro.prohibidas, "el enlace no debe provocar una petición a organismo-plataforma").toEqual([]);
    await context.close();
  });

  test("QA_TC08 gestor: ?hilo con un valor fuera del enum abre la pestaña por defecto", async ({ browser }) => {
    exigir(GESTOR);
    const muro = new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite! });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!, "Gestor-Plataforma "));

    const card = tarjeta(SECCION.gestor(page));
    await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
    expect(muro.hilosPedidos).toEqual(["gestor-organismo"]);
    expect(muro.prohibidas).toEqual([]);
    await context.close();
  });

  test("QA_TC09 organismo: ?hilo=gestor-organismo abre «Empresa»; ?hilo=gestor-plataforma se ignora (G5)", async ({ browser }) => {
    exigir(OT);
    exigirDatos("organismo");
    const { context, page } = await abrirComo(browser, OT);

    const muro = new MuroSimulado({ familia: "ot", tramite: DATOS.tramite! });
    await muro.instalar(page);
    await page.goto(urlOt(DATOS.organismo!, DATOS.tramite!, "gestor-organismo"));
    await comprobarSeleccion(page, SECCION.ot(page), "Empresa");
    expect(muro.hilosPedidos[0]).toBe("gestor-organismo");

    await page.unrouteAll({ behavior: "ignoreErrors" });
    const muro2 = new MuroSimulado({ familia: "ot", tramite: DATOS.tramite! });
    await muro2.instalar(page);
    await page.goto(urlOt(DATOS.organismo!, DATOS.tramite!, "gestor-plataforma"));
    const card = tarjeta(SECCION.ot(page));
    await expect(barra(card)).toBeVisible();
    await expect(pestana(card, "Plataforma")).toHaveAttribute("aria-selected", "true");
    expect(muro2.hilosPedidos).toEqual(["organismo-plataforma"]);
    expect([...muro.prohibidas, ...muro2.prohibidas]).toEqual([]);
    await context.close();
  });

  test("QA_TC10 Super Admin: ?hilo=gestor-plataforma abre «Empresa» en Operación", async ({ browser }) => {
    exigir(SA);
    exigirDatos("tenant");
    const muro = new MuroSimulado({ familia: "sa", tramite: DATOS.tramite! });
    const { context, page } = await abrirComo(browser, SA);
    await muro.instalar(page);
    await page.goto(urlOperacion(DATOS.tramite!, DATOS.tenant!, "gestor-plataforma"));
    await comprobarSeleccion(page, SECCION.superadmin(page), "Empresa");
    expect(muro.hilosPedidos[0]).toBe("gestor-plataforma");
    expect(muro.prohibidas).toEqual([]);
    await context.close();
  });
});
