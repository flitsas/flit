import { expect, test } from "@playwright/test";
import {
  DATOS,
  GESTOR,
  LIT,
  MuroSimulado,
  SECCION,
  abrirComo,
  barra,
  botonPublicar,
  compositor,
  exigir,
  exigirDatos,
  pestana,
  tarjeta,
  urlGestor,
} from "./muro-comun";

/**
 * MURO SIMULADO (page.route sobre R1-R3). HU #15076 (A5: «Los 7 estados», CF-8) y D-sec-1 (429). Spec-ui §2.5-§2.9,
 * A-7, A-9, A-11, A-13, A-14.
 *
 * - No disponible sin organismo: tarjeta compacta (sin barra ni compositor) con el literal de §2.7; el texto libre del
 *   servidor no se pinta.
 * - 429: el literal cerrado «Estás enviando mensajes muy rápido; espera un momento.» y el texto se queda en el cuadro.
 * - Vacío, error de carga con «Reintentar» y «publicado sin destinatario».
 *
 * Necesita: GESTOR y E2E_MURO_TRAMITE_ID. Opcional E2E_MURO_TRAMITE_SIN_OT_ID: si viene, QA_TC11 abre ese trámite real (sin
 * organismo) y deja pasar el GET real; si no, simula `cannotPublishCode = organismo_no_asignado` sobre E2E_MURO_TRAMITE_ID.
 * FASE 3: si la tarjeta compacta (A-14) se decide por el estado del trámite y no por la respuesta del muro, la variante
 * simulada no aplica y QA_TC11 necesita E2E_MURO_TRAMITE_SIN_OT_ID.
 */
test.describe("Muro del gestor — estados", () => {
  test.beforeEach(() => {
    exigir(GESTOR);
    exigirDatos("tramite");
  });

  test("QA_TC11 sin organismo asignado: tarjeta compacta con el motivo, sin pestañas ni compositor", async ({ browser }) => {
    const { context, page } = await abrirComo(browser, GESTOR);
    const real = DATOS.tramiteSinOrganismo;
    if (!real) {
      await new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite!, cannotPublishCode: "organismo_no_asignado" }).instalar(page);
    }
    await page.goto(urlGestor(real ?? DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));

    const aviso = card.getByTestId("muro-mensajes-no-disponible");
    await expect(aviso).toHaveText(LIT.noDisponibleSinOrganismo);
    await expect(aviso).toHaveAttribute("role", "status");
    await expect(card.getByRole("heading", { name: LIT.titulo })).toBeVisible();
    await expect(barra(card)).toHaveCount(0);
    await expect(compositor(card)).toHaveCount(0);
    await expect(card.getByText("texto del servidor que la UI no pinta")).toHaveCount(0);
    await context.close();
  });

  test("QA_TC12 429 al publicar: literal de rate limit y el texto sigue en el cuadro", async ({ browser }) => {
    const muro = new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite!, post429: true });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));

    await compositor(card).fill("Mensaje de ejemplo que choca con el límite");
    await botonPublicar(card).click();
    await expect(card.getByText(LIT.rateLimit, { exact: true })).toBeVisible();
    await expect(compositor(card)).toHaveValue("Mensaje de ejemplo que choca con el límite");
    // No se confunde con el error genérico de publicar ni deja un mensaje fantasma en la lista.
    await expect(card.getByText(LIT.errorPublicar)).toHaveCount(0);
    await expect(card.locator("[data-testid^='muro-mensaje-']")).toHaveCount(0);
    expect(muro.escrituras.map((p) => p.metodo)).toEqual(["POST"]);
    await context.close();
  });

  test("QA_TC13 vacío con compositor en «Organismo»", async ({ browser }) => {
    const muro = new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite! });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));
    await expect(card.getByTestId("muro-mensajes-empty")).toHaveText(LIT.vacioOrganismo);
    await expect(compositor(card)).toBeVisible();
    await context.close();
  });

  test("QA_TC14 error de carga con «Reintentar» que recarga solo ese hilo", async ({ browser }) => {
    const muro = new MuroSimulado({ familia: "gestor", tramite: DATOS.tramite!, getFalla: ["gestor-organismo"] });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));

    const error = card.getByTestId("muro-mensajes-error");
    await expect(error).toHaveAttribute("role", "alert");
    await expect(error).toContainText(LIT.errorCargaTitulo);
    await expect(error).toContainText(LIT.errorCargaCuerpo);
    await expect(card.getByText("detalle del servidor")).toHaveCount(0);

    muro.reparar();
    await error.getByRole("button", { name: LIT.reintentar, exact: true }).click();
    await expect(card.getByTestId("muro-mensajes-empty")).toBeVisible();
    expect(muro.hilosPedidos, "reintentar no pide la otra pestaña").toEqual(["gestor-organismo"]);
    await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
    await context.close();
  });

  test("QA_TC15 publicado sin destinatario: aviso informativo y el mensaje queda en la lista", async ({ browser }) => {
    const muro = new MuroSimulado({
      familia: "gestor",
      tramite: DATOS.tramite!,
      despachoOmitido: true,
      counterpartHasRecipients: false,
    });
    const { context, page } = await abrirComo(browser, GESTOR);
    await muro.instalar(page);
    await page.goto(urlGestor(DATOS.tramite!));
    const card = tarjeta(SECCION.gestor(page));

    await compositor(card).fill("Mensaje de ejemplo sin destinatario");
    await botonPublicar(card).click();
    await expect(card.getByTestId("muro-mensajes-sin-destinatario")).toHaveText(LIT.sinDestinatarioOrganismo);
    await expect(card.getByText("Mensaje de ejemplo sin destinatario", { exact: true })).toBeVisible();
    await expect(compositor(card)).toHaveValue("");
    await context.close();
  });
});
