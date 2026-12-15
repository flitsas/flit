import { expect, test } from "@playwright/test";
import {
  DATOS,
  LIT,
  MuroSimulado,
  SA,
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
 * MURO SIMULADO (page.route sobre R8-R10). HU #15082 (B5). Spec-ui §1 (superadmin), §2.8, A-4, A-5, A-12.
 *
 * El Super Admin en Operación ve «Organismo» · «Empresa» · «Empresa y organismo». La última es de solo lectura: candado y
 * «(solo lectura)» en el rótulo, aviso fijo de §2.8 en lugar del compositor, sin «Editar» aunque haya mensajes, y no se
 * pide hasta abrirla.
 *
 * Necesita: SA (E2E_TRAM_SA_*), E2E_MURO_TRAMITE_ID y E2E_MURO_TENANT_ID (deep link de Operación `?instanceId=&t=`).
 */
test.describe("Muro — Super Admin en Operación", () => {
  test.beforeEach(() => {
    exigir(SA);
    exigirDatos("tramite", "tenant");
  });

  test("QA_TC04 SA lee «Empresa y organismo» en solo lectura y no publica en ella", async ({ browser }) => {
    const muro = new MuroSimulado({
      familia: "sa",
      tramite: DATOS.tramite!,
      mensajes: {
        "organismo-plataforma": [mensaje("organismo-plataforma", "OT", "Mensaje de ejemplo del organismo")],
        "gestor-organismo": [
          mensaje("gestor-organismo", "GESTOR", "Consulta de ejemplo de la empresa"),
          mensaje("gestor-organismo", "OT", "Respuesta de ejemplo del organismo"),
        ],
      },
    });
    const { context, page } = await abrirComo(browser, SA);
    await muro.instalar(page);
    await page.goto(urlOperacion(DATOS.tramite!, DATOS.tenant!));
    const card = tarjeta(SECCION.superadmin(page));

    await test.step("Pestañas y orden (A-1); por defecto «Organismo»", async () => {
      await expect(barra(card)).toBeVisible();
      expect(await rotulosPestanas(card)).toEqual(["organismo", "empresa", "empresa y organismo"]);
      await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
      await expect(compositor(card)).toBeVisible();
      expect(muro.hilosPedidos, "«Empresa y organismo» no se pide sin abrirla (A-5)").toEqual(["organismo-plataforma"]);
    });

    await test.step("El rótulo de «Empresa y organismo» anuncia solo lectura (A-4)", async () => {
      await expect(barra(card).getByRole("tab", { name: /^Empresa y organismo\s*\(solo lectura\)$/i })).toBeVisible();
    });

    await test.step("Abrirla muestra la conversación sin compositor ni «Editar» y con el aviso de §2.8 (A-4, A-12)", async () => {
      await pestana(card, "Empresa y organismo").click();
      await expect(card.getByText("Consulta de ejemplo de la empresa")).toBeVisible();
      await expect(card.getByText("Respuesta de ejemplo del organismo")).toBeVisible();
      await expect(card.getByTestId("muro-mensajes-solo-lectura")).toHaveText(LIT.soloLecturaSa);
      await expect(compositor(card)).toHaveCount(0);
      await expect(card.getByRole("button", { name: "Publicar", exact: true })).toHaveCount(0);
      await expect(card.getByRole("button", { name: /^Editar/ })).toHaveCount(0);
    });

    await test.step("Sin escrituras ni rutas ajenas", async () => {
      expect(muro.hilosPedidos).toEqual(["organismo-plataforma", "gestor-organismo"]);
      expect(muro.escrituras, "el SA no publica en «Empresa y organismo»").toEqual([]);
      expect(muro.prohibidas).toEqual([]);
    });
    await context.close();
  });
});
