import { expect, test } from "@playwright/test";
import {
  DATOS,
  GESTOR,
  MuroSimulado,
  OT,
  SECCION,
  abrirComo,
  barra,
  exigir,
  exigirDatos,
  mensaje,
  pestana,
  rotulosPestanas,
  tarjeta,
  urlGestor,
  urlOt,
} from "./muro-comun";

/**
 * MURO SIMULADO (page.route sobre R1-R10; la suite hace falta para el login y para abrir la superficie).
 * HU #15076 (A5, G3), #15081 (B4, G3) y #15077 (A6, G5). Spec-ui A-1, A-5.
 *
 * - El gestor ve solo «Organismo» y «Plataforma», nunca una pestaña de organismo-plataforma, y no dispara ninguna petición a
 *   ese hilo ni a rutas de otra superficie (G3).
 * - El organismo ve solo «Plataforma» y «Empresa», y nunca pide gestor-plataforma (G5).
 * - Carga perezosa: al abrir solo se pide el hilo activo; volver a una pestaña ya abierta no vuelve a pedir.
 *
 * Necesita: GESTOR y OT, E2E_MURO_TRAMITE_ID y E2E_MURO_OT_ID (cualquier trámite que abra las dos superficies).
 */
test.describe("Muro — visibilidad de hilos por actor", () => {
  test.beforeEach(() => exigirDatos("tramite"));

  test("QA_TC02 gestor: pestañas Organismo y Plataforma, sin organismo-plataforma en DOM ni red (G3)", async ({ browser }) => {
    exigir(GESTOR);
    const muro = new MuroSimulado({
      familia: "gestor",
      tramite: DATOS.tramite!,
      mensajes: {
        "gestor-organismo": [mensaje("gestor-organismo", "OT", "Mensaje de ejemplo del organismo")],
        "gestor-plataforma": [mensaje("gestor-plataforma", "SUPER_ADMIN", "Mensaje de ejemplo de la plataforma")],
        // Si el FE pidiera este hilo, el texto aparecería: no debe aparecer nunca.
        "organismo-plataforma": [mensaje("organismo-plataforma", "OT", "PRIVADO organismo-plataforma")],
      },
    });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));

    await expect(barra(card)).toBeVisible();
    expect(await rotulosPestanas(card)).toEqual(["organismo", "plataforma"]);
    await expect(barra(card).getByRole("tab", { name: /organismo y plataforma|empresa/i })).toHaveCount(0);
    await expect(card.getByText("Mensaje de ejemplo del organismo")).toBeVisible();
    expect(muro.hilosPedidos, "al abrir solo se pide el hilo activo (A-5)").toEqual(["gestor-organismo"]);

    await pestana(card, "Plataforma").click();
    await expect(card.getByText("Mensaje de ejemplo de la plataforma")).toBeVisible();
    const getsOrganismo = muro.getsDe("gestor-organismo");
    await pestana(card, "Organismo").click();
    await expect(card.getByText("Mensaje de ejemplo del organismo")).toBeVisible();
    expect(muro.getsDe("gestor-organismo"), "volver a una pestaña ya cargada no vuelve a pedir (A-5)").toBe(getsOrganismo);
    expect(muro.hilosPedidos).toEqual(["gestor-organismo", "gestor-plataforma"]);

    await expect(page.getByText("PRIVADO organismo-plataforma")).toHaveCount(0);
    expect(muro.prohibidas, "peticiones a hilos o rutas que el gestor no puede ver (G3)").toEqual([]);
    await context.close();
  });

  test("QA_TC03 organismo: pestañas Plataforma y Empresa, sin gestor-plataforma en DOM ni red (G5)", async ({ browser }) => {
    exigir(OT);
    exigirDatos("organismo");
    const muro = new MuroSimulado({
      familia: "ot",
      tramite: DATOS.tramite!,
      mensajes: {
        "organismo-plataforma": [mensaje("organismo-plataforma", "SUPER_ADMIN", "Mensaje de ejemplo de la plataforma")],
        "gestor-organismo": [mensaje("gestor-organismo", "GESTOR", "Mensaje de ejemplo de la empresa")],
        "gestor-plataforma": [mensaje("gestor-plataforma", "GESTOR", "PRIVADO gestor-plataforma")],
      },
    });
    const { context, page } = await abrirComo(browser, OT);
    await muro.instalar(page);
    await page.goto(urlOt(DATOS.organismo!, DATOS.tramite!));
    const card = tarjeta(SECCION.ot(page));

    await expect(barra(card)).toBeVisible();
    expect(await rotulosPestanas(card)).toEqual(["plataforma", "empresa"]);
    await expect(pestana(card, "Plataforma")).toHaveAttribute("aria-selected", "true");
    await expect(card.getByText("Mensaje de ejemplo de la plataforma")).toBeVisible();
    // G1: lo de un hilo no aparece en el otro.
    await expect(card.getByText("Mensaje de ejemplo de la empresa")).toHaveCount(0);

    await pestana(card, "Empresa").click();
    await expect(card.getByText("Mensaje de ejemplo de la empresa")).toBeVisible();
    await expect(card.getByText("Mensaje de ejemplo de la plataforma")).toHaveCount(0);

    await expect(page.getByText("PRIVADO gestor-plataforma")).toHaveCount(0);
    expect(muro.hilosPedidos).toEqual(["organismo-plataforma", "gestor-organismo"]);
    expect(muro.prohibidas, "peticiones a hilos o rutas que el organismo no puede ver (G5)").toEqual([]);
    await context.close();
  });
});
