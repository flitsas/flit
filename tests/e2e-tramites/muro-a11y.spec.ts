import fs from "node:fs";
import path from "node:path";
import { expect, test } from "@playwright/test";
import {
  CAPTURAS,
  DATOS,
  GESTOR,
  MuroSimulado,
  SECCION,
  abrirComo,
  barra,
  botonPublicar,
  compositor,
  exigir,
  exigirDatos,
  mensaje,
  pestana,
  revisarTemas,
  tarjeta,
  urlGestor,
} from "./muro-comun";

/**
 * MURO SIMULADO (page.route sobre R1-R3). HU #15076 (A5) y #15081 (B4, pestaña Plataforma). Spec-ui A-15 a A-22.
 *
 * - axe sin violaciones serias ni críticas en la tarjeta, en tema claro y oscuro, con capturas (evidencia de la auditoría UI).
 * - Teclado: ← → entre pestañas, Inicio/Fin; tras publicar, el foco vuelve al cuadro.
 * - 360 px: sin scroll horizontal de la página, la pestaña activa a la vista y «Publicar» a ancho completo.
 *
 * Necesita: GESTOR y E2E_MURO_TRAMITE_ID.
 */
const SELECTOR_TARJETA = "#tramite-mensajes [data-testid='tramite-muro-mensajes-card']";

test.describe("Muro del gestor — accesibilidad, temas y 360 px", () => {
  test.beforeEach(() => {
    exigir(GESTOR);
    exigirDatos("tramite");
  });

  const muroConMensajes = () =>
    new MuroSimulado({
      familia: "gestor",
      tramite: DATOS.tramite!,
      mensajes: {
        "gestor-organismo": [
          mensaje("gestor-organismo", "GESTOR", "Mensaje propio de ejemplo", true),
          mensaje("gestor-organismo", "OT", "Respuesta de ejemplo del organismo"),
        ],
        "gestor-plataforma": [mensaje("gestor-plataforma", "SUPER_ADMIN", "Mensaje de ejemplo de la plataforma")],
      },
    });

  test("QA_TC16 axe en claro y oscuro con capturas (A-18, A-20)", async ({ browser }) => {
    const muro = muroConMensajes();
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));
    await expect(card.getByText("Mensaje propio de ejemplo")).toBeVisible();

    await revisarTemas(page, card, "muro-gestor-organismo", SELECTOR_TARJETA);
    await pestana(card, "Plataforma").click();
    await expect(card.getByText("Mensaje de ejemplo de la plataforma")).toBeVisible();
    await revisarTemas(page, card, "muro-gestor-plataforma", SELECTOR_TARJETA);
    await context.close();
  });

  test("QA_TC17 teclado: flechas, Inicio y Fin en la barra; foco al cuadro tras publicar (A-15, A-17)", async ({ browser }) => {
    const muro = muroConMensajes();
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));
    await expect(barra(card)).toBeVisible();

    await pestana(card, "Organismo").focus();
    await page.keyboard.press("ArrowRight");
    await expect(pestana(card, "Plataforma")).toBeFocused();
    await expect(pestana(card, "Plataforma")).toHaveAttribute("aria-selected", "true");
    await page.keyboard.press("Home");
    await expect(pestana(card, "Organismo")).toBeFocused();
    await page.keyboard.press("End");
    await expect(pestana(card, "Plataforma")).toBeFocused();
    await page.keyboard.press("ArrowLeft");
    await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");

    // tabpanel enlazado a su pestaña.
    const controla = await pestana(card, "Organismo").getAttribute("aria-controls");
    expect(controla).toBeTruthy();
    await expect(page.locator(`[id="${controla}"]`)).toHaveAttribute("role", "tabpanel");

    await compositor(card).fill("Mensaje de ejemplo por teclado");
    await page.keyboard.press("Control+Enter");
    await expect(card.getByText("Mensaje de ejemplo por teclado", { exact: true })).toBeVisible();
    await expect(compositor(card)).toBeFocused();
    expect(muro.escrituras.map((p) => p.metodo)).toEqual(["POST"]);
    await context.close();
  });

  test("QA_TC18 360 px: sin scroll horizontal, pestaña activa visible y «Publicar» a ancho completo (A-22)", async ({ browser }) => {
    const muro = muroConMensajes();
    const { context, page } = await abrirComo(browser, GESTOR);
    await page.setViewportSize({ width: 360, height: 800 });
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!, "gestor-plataforma"));
    const card = tarjeta(SECCION.gestor(page));

    await expect(pestana(card, "Plataforma")).toBeInViewport();
    const desborde = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(desborde, "scroll horizontal de la página a 360 px").toBeLessThanOrEqual(0);

    const anchoBoton = (await botonPublicar(card).boundingBox())?.width ?? 0;
    const anchoCompositor = (await compositor(card).boundingBox())?.width ?? 0;
    expect(anchoBoton, "«Publicar» a ancho completo (< 640 px)").toBeGreaterThanOrEqual(anchoCompositor - 2);
    fs.mkdirSync(CAPTURAS, { recursive: true });
    await card.screenshot({ path: path.join(CAPTURAS, "muro-gestor-360.png") });
    await context.close();
  });
});
