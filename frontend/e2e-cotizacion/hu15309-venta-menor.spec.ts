import type { Page } from "playwright/test";
import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { llamadas } from "./escenarios";
import { axe, capturar, conPeticion, escribir, sinDesborde } from "./ui";
import { cotizarEnPantalla, crearTramite, panel, rutaCotizacion, sembrarTarifas } from "./tramites";

test.beforeAll(sembrarTarifas);

const AVISO = "El valor de venta es menor al avalúo sugerido";
const venta = (p: Page) => p.locator("#comercial-valor");
const enBase = (id: string) => Number(sql(`SELECT valor_venta FROM tramites.procedure_instance_commercial WHERE procedure_instance_id = ${lit(id)}`)[0][0]);

test("HU15309 AC1 venta menor al avalúo: avisa, deja guardar y la venta sigue ahí", async ({ paginaComo }, info) => {
  const t = crearTramite({ paso: "documentos" });
  const p = await paginaComo("gestor");
  await p.goto(`/tramites/${t.id}`);
  await expect(venta(p)).toHaveValue("40.000.000", { timeout: 90_000 });
  const comercial = p.getByRole("form", { name: "Datos comerciales del trámite" });
  await expect(comercial.getByText(AVISO)).toHaveCount(0);
  await expect(comercial.getByRole("button", { name: "Aceptar valor sugerido" })).toBeVisible();
  await escribir(venta(p), "30000000");
  await expect(comercial.getByText(AVISO)).toBeVisible();
  await comercial.scrollIntoViewIfNeeded();
  await capturar(p, info, "aviso");
  const r = await conPeticion(p, "PUT", /\/commercial$/, () => p.getByRole("button", { name: /Continuar/ }).last().click());
  expect(r.status, JSON.stringify(r.recibido)).toBeLessThan(300);
  expect(enBase(t.id)).toBe(30_000_000);
  // Una consulta del avalúo en toda la edición: escribir no la repite.
  expect(llamadas(t.placa).filter((l) => l.metodo === "ConsultarAvaluos")).toHaveLength(1);

  await expect(p.getByRole("heading", { name: "Validación de Identidad" })).toBeVisible();
  await p.getByRole("button", { name: /^Paso \d+: Resumen/ }).click();
  await expect(panel(p)).toBeVisible({ timeout: 60_000 });
  const q = await cotizarEnPantalla(p);
  expect([q.recibido.saleBelowAppraisal, q.recibido.saleCop]).toEqual([true, 30_000_000]);
  await expect(panel(p).getByText(`${AVISO} (Fasecolda).`)).toBeVisible();
  await capturar(p, info, "aviso-cotizacion", panel(p));
  expect(enBase(t.id)).toBe(30_000_000);
});

test("HU15309 AC2 aceptar el sugerido quita el aviso y una venta igual no lo muestra", async ({ paginaComo }) => {
  const t = crearTramite({ paso: "documentos", venta: 30_000_000 });
  const p = await paginaComo("gestor");
  await p.goto(`/tramites/${t.id}`);
  const comercial = p.getByRole("form", { name: "Datos comerciales del trámite" });
  await expect(comercial.getByText(AVISO)).toBeVisible({ timeout: 90_000 });
  await comercial.getByRole("button", { name: "Aceptar valor sugerido" }).click();
  await expect(venta(p)).toHaveValue("38.000.000");
  await expect(comercial.getByText(AVISO)).toHaveCount(0);
  const igual = crearTramite({ venta: 38_000_000 });
  expect((await llamar("gestor", "POST", rutaCotizacion(igual.id), { currentQuoteId: null })).json.saleBelowAppraisal).toBe(false);
});

for (const v of [{ ancho: 375, alto: 667 }, { ancho: 1440, alto: 900, oscuro: true }]) {
  test(`HU15309 el aviso cabe y se lee a ${v.ancho}`, async ({ paginaComo }, info) => {
    const t = crearTramite({ paso: "documentos", venta: 30_000_000 });
    const p = await paginaComo("gestor", v);
    await p.goto(`/tramites/${t.id}`);
    const comercial = p.getByRole("form", { name: "Datos comerciales del trámite" });
    await expect(comercial.getByText(AVISO)).toBeVisible({ timeout: 90_000 });
    await capturar(p, info, "aviso", comercial);
    await sinDesborde(p);
    // Solo el aviso: «Usar», en la misma tarjeta, no tiene contraste en oscuro desde antes de la cotización.
    expect(await axe(p, "#comercial-valor-aviso")).toEqual([]);
  });
}
