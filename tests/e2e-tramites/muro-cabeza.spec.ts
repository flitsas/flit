import { expect, test } from "@playwright/test";
import {
  CABEZA,
  DATOS,
  EMPRESA_EJEMPLO,
  LIT,
  MuroSimulado,
  SECCION,
  abrirComo,
  barra,
  compositor,
  exigir,
  exigirDatos,
  mensaje,
  pestana,
  rotulosPestanas,
  tarjeta,
  urlOperacion,
} from "./muro-comun";

/**
 * MURO SIMULADO (page.route sobre R4, ruta de red). HU #15081 (B4); backend en #15079 (B2). Spec-ui §1 (gestor-cabeza),
 * §2.3, §2.8, A-3.
 *
 * La cabeza de red abre un trámite de una compañía hija desde Operación (TramiteDetalleModal en consultaMode): ve
 * «Organismo» y «Plataforma», ambas en solo lectura, sin compositor ni «Editar»; todo GET va por
 * /api/v1/tramites/network/instances/{id}/messages y nunca hay POST/PATCH ni pestaña de organismo-plataforma (G3).
 *
 * Necesita: CABEZA (E2E_TRAM_CABEZA_*), E2E_MURO_TRAMITE_HIJA_ID y E2E_MURO_TENANT_HIJA_ID (trámite de una hija de la red).
 * FASE 3: confirmar que el deep link de Operación `?instanceId=&t=` abre el modal en consultaMode para la cabeza; si el
 * carril fe1 lo abre desde la vista de red, ajustar solo la navegación.
 */
test.describe("Muro — cabeza de red en solo lectura", () => {
  test.beforeEach(() => {
    exigir(CABEZA);
    exigirDatos("tramiteHija", "tenantHija");
  });

  test("QA_TC05 cabeza lee los dos hilos del gestor de su hija sin poder escribir", async ({ browser }) => {
    const muro = new MuroSimulado({
      familia: "red",
      tramite: DATOS.tramiteHija!,
      mensajes: {
        "gestor-organismo": [mensaje("gestor-organismo", "OT", "Mensaje de ejemplo del organismo", false)],
        "gestor-plataforma": [mensaje("gestor-plataforma", "GESTOR", "Mensaje de ejemplo de la hija", false)],
        "organismo-plataforma": [mensaje("organismo-plataforma", "OT", "PRIVADO organismo-plataforma")],
      },
    });
    const { context, page } = await abrirComo(browser, CABEZA);
    await muro.instalar(page);
    await page.goto(urlOperacion(DATOS.tramiteHija!, DATOS.tenantHija!));
    const card = tarjeta(SECCION.cabeza(page));

    await test.step("Pestañas Organismo y Plataforma, por defecto Organismo, con la ayuda de la cabeza (§2.3)", async () => {
      await expect(barra(card)).toBeVisible();
      expect(await rotulosPestanas(card)).toEqual(["organismo", "plataforma"]);
      await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
      await expect(card.getByText(LIT.ayudaCabeza(EMPRESA_EJEMPLO), { exact: true })).toBeVisible();
    });

    for (const rotulo of ["Organismo", "Plataforma"] as const) {
      await test.step(`«${rotulo}»: solo lectura, sin compositor ni «Editar» (A-3, CF-7)`, async () => {
        await pestana(card, rotulo).click();
        await expect(card.getByText(rotulo === "Organismo" ? "Mensaje de ejemplo del organismo" : "Mensaje de ejemplo de la hija")).toBeVisible();
        await expect(card.getByTestId("muro-mensajes-solo-lectura")).toHaveText(LIT.soloLecturaCabeza(EMPRESA_EJEMPLO));
        await expect(compositor(card)).toHaveCount(0);
        await expect(card.getByRole("button", { name: "Publicar", exact: true })).toHaveCount(0);
        await expect(card.getByRole("button", { name: /^Editar/ })).toHaveCount(0);
      });
    }

    await test.step("Solo la ruta de red, sin escrituras ni organismo-plataforma (B4 negativos, G3)", async () => {
      await expect(page.getByText("PRIVADO organismo-plataforma")).toHaveCount(0);
      expect(muro.hilosPedidos).toEqual(["gestor-organismo", "gestor-plataforma"]);
      expect(muro.peticiones.every((p) => p.familia === "red"), "la cabeza solo usa /tramites/network/…/messages").toBe(true);
      expect(muro.escrituras, "la cabeza no dispara escrituras").toEqual([]);
      expect(muro.prohibidas).toEqual([]);
    });
    await context.close();
  });
});
