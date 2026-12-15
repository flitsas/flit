import { expect, test } from "@playwright/test";
import {
  DATOS,
  GESTOR,
  LIT,
  OT,
  SECCION,
  abrirComo,
  barra,
  botonPublicar,
  compositor,
  escapar,
  espiarMuro,
  exigir,
  exigirDatos,
  historial,
  pestana,
  rotulosPestanas,
  tarjeta,
  textoUnico,
  urlGestor,
  urlOt,
} from "./muro-comun";

/**
 * MURO REAL (suite + datos reales; sin page.route). HU #15076 (A5) y #15077 (A6); ejercita además el backend de #15073 (A2),
 * #15074 (A3) y #15075 (A4).
 *
 * Gestor publica en «Organismo» → el organismo lo ve en «Empresa» y responde → el gestor ve la respuesta en «Organismo».
 * De paso comprueba contra el backend real G3 (el gestor no pide organismo-plataforma) y G5 (el organismo no pide
 * gestor-plataforma).
 *
 * Necesita: GESTOR y OT (E2E_TRAM_GESTOR_*, E2E_TRAM_OT_*), E2E_MURO_TRAMITE_ID (trámite de la empresa de GESTOR, con
 * organismo asignado y en RecibidosPorOrganismo o posterior) y E2E_MURO_OT_ID (ese organismo, al que pertenece OT).
 * Publica dos mensajes reales por corrida (lejos del tope de 10 POST/min del gestor). Usuarios distintos ⇒ los dos
 * contextos pueden convivir; la sesión de cada uno se abre una sola vez.
 */
test.describe.configure({ mode: "serial" });

test.describe("Muro Gestor↔Organismo — ida y vuelta real", () => {
  test.beforeEach(() => {
    exigir(GESTOR, OT);
    exigirDatos("tramite", "organismo");
  });

  test("QA_TC01 gestor publica en Organismo, el organismo lo ve en Empresa y responde, el gestor ve la respuesta", async ({ browser }) => {
    const tramite = DATOS.tramite!;
    const organismo = DATOS.organismo!;
    const delGestor = textoUnico("Consulta del gestor");
    const delOrganismo = textoUnico("Respuesta del organismo");

    const gestor = await abrirComo(browser, GESTOR);
    const ot = await abrirComo(browser, OT);
    const vistasGestor = espiarMuro(gestor.page);
    const vistasOt = espiarMuro(ot.page);

    await test.step("Gestor: la tarjeta abre en «Organismo» con solo Organismo y Plataforma (A-1, G3)", async () => {
      await gestor.page.goto(urlGestor(tramite));
      const card = tarjeta(SECCION.gestor(gestor.page));
      await expect(barra(card)).toBeVisible();
      expect(await rotulosPestanas(card)).toEqual(["organismo", "plataforma"]);
      await expect(pestana(card, "Organismo")).toHaveAttribute("aria-selected", "true");
    });

    await test.step("Gestor publica en «Organismo» (A5: publicar)", async () => {
      const card = tarjeta(SECCION.gestor(gestor.page));
      await expect(compositor(card)).toHaveAccessibleName("Mensaje para el organismo de tránsito");
      await compositor(card).fill(delGestor);
      await botonPublicar(card).click();
      await expect(historial(card).getByText(delGestor, { exact: true })).toBeVisible();
      await expect(compositor(card)).toHaveValue("");
      // «Mensaje publicado.» o su variante sin destinatario (A-10 / A-13): las dos empiezan igual.
      await expect(card.getByText(new RegExp(`^${escapar(LIT.publicado)}`)).first()).toBeAttached();
    });

    await test.step("Organismo: abre el trámite en «Empresa» y ve el mensaje del gestor (A6, G1)", async () => {
      await ot.page.goto(urlOt(organismo, tramite));
      const card = tarjeta(SECCION.ot(ot.page));
      await expect(barra(card)).toBeVisible();
      expect(await rotulosPestanas(card)).toEqual(["plataforma", "empresa"]);
      // Pestaña por defecto del OT: «Plataforma» (UI D-3). El mensaje del gestor NO está ahí (G1).
      await expect(pestana(card, "Plataforma")).toHaveAttribute("aria-selected", "true");
      await expect(historial(card).getByText(delGestor, { exact: true })).toHaveCount(0);
      await pestana(card, "Empresa").click();
      await expect(historial(card).getByText(delGestor, { exact: true })).toBeVisible();
    });

    await test.step("Organismo responde en «Empresa»", async () => {
      const card = tarjeta(SECCION.ot(ot.page));
      await expect(compositor(card)).toHaveAccessibleName("Mensaje para la empresa gestora");
      await compositor(card).fill(delOrganismo);
      await botonPublicar(card).click();
      await expect(historial(card).getByText(delOrganismo, { exact: true })).toBeVisible();
    });

    await test.step("Gestor: «Actualizar» trae la respuesta con autor «Nombre · Entidad» (CF-2)", async () => {
      const card = tarjeta(SECCION.gestor(gestor.page));
      await card.getByRole("button", { name: "Actualizar", exact: true }).click();
      const respuesta = historial(card).locator("[data-testid^='muro-mensaje-']").filter({ hasText: delOrganismo });
      await expect(respuesta).toBeVisible();
      // Línea de metadatos: «{Nombre} · {Entidad}»; sin la pastilla vieja «Organismo de Tránsito».
      await expect(respuesta).toContainText(" · ");
      await expect(respuesta.getByText("Organismo de Tránsito", { exact: true })).toHaveCount(0);
      // El mensaje del organismo no es propio: sin «Editar» (A5 negativo: no editar ajenos).
      await expect(respuesta.getByRole("button", { name: /^Editar/ })).toHaveCount(0);
    });

    await test.step("G3/G5 contra el backend real: ninguna petición a un hilo ajeno", async () => {
      expect(vistasGestor.filter((v) => v.hilo === "organismo-plataforma"), "gestor pidió organismo-plataforma (G3)").toEqual([]);
      expect(vistasGestor.every((v) => v.familia === "gestor"), "gestor usó otra familia de rutas").toBe(true);
      expect(vistasOt.filter((v) => v.hilo === "gestor-plataforma"), "OT pidió gestor-plataforma (G5)").toEqual([]);
    });

    await gestor.context.close();
    await ot.context.close();
  });
});
