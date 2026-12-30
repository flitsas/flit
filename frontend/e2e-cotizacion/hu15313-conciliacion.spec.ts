import type { Page } from "playwright/test";
import { expect, test } from "./base";
import { OTRA_EMPRESA } from "./entorno";
import { abrirDetalle, conciliacion, conciliar, crearAprobado, crearTramite, MONTOS, pesos, ponerEstado, rutaCotizacion, sembrarTarifas, tarjeta, type TramitePrueba } from "./tramites";
import { capturar, conPeticion, escrituras } from "./ui";
import { llamar } from "./api";

test.beforeAll(sembrarTarifas);

const POST = /\/quote\/reconciliations$/;
const campo = (p: Page) => conciliacion(p).getByLabel("Valor de la factura del organismo");
const registrar = (p: Page) => conciliacion(p).getByRole("button", { name: "Registrar factura" });
async function abrir(p: Page, t: TramitePrueba) {
  await abrirDetalle(p, t);
  await expect(conciliacion(p)).toBeVisible();
}

test("HU15313 AC1 registra la factura, la reemplaza con confirmación y deja el historial", async ({ paginaComo }, info) => {
  const { t, cotizacion } = await crearAprobado({ empresa: OTRA_EMPRESA });
  const p = await paginaComo("superA");
  await abrir(p, t);
  const zona = conciliacion(p);
  await expect(zona.getByText("Aún no se ha registrado la factura del organismo.")).toBeVisible();
  await expect(tarjeta(p).getByText("Estimación hasta conciliar.")).toBeVisible();
  await capturar(p, info, "vacio", zona);
  await campo(p).click();
  await p.keyboard.type("300.000");
  const r = await conPeticion(p, "POST", POST, () => registrar(p).click());
  expect(r.status, JSON.stringify(r.recibido)).toBe(201);
  expect(r.enviado).toEqual({ quoteId: cotizacion.id, currentReconciliationId: null, invoiceAmountCop: 300_000 });
  await expect(zona.getByText("Factura registrada.").filter({ visible: true }).first()).toBeVisible();
  await expect(zona.getByText("La factura cobró más que lo cotizado.")).toBeVisible();
  await expect(zona.getByText(/^\+\$\s21\.000$/).first()).toBeVisible();
  // La cotización se vuelve a leer y dice que ya hay conciliación.
  await expect(tarjeta(p).getByText(/Factura \$\s300\.000\. Diferencia/)).toBeVisible();
  await expect(tarjeta(p).getByText(pesos(cotizacion.totalCop), { exact: true })).toBeVisible();
  await capturar(p, info, "registrada", zona);

  await campo(p).click();
  await p.keyboard.type("250000");
  await registrar(p).click();
  const pregunta = zona.getByText("¿Registrar $ 250.000 como la nueva factura? La conciliación anterior quedará en el historial.");
  await expect(pregunta).toBeFocused();
  await capturar(p, info, "confirmacion", zona);
  // Escape cierra solo la pregunta, no el detalle.
  expect(await escrituras(p, () => p.keyboard.press("Escape"), "/reconciliations")).toEqual([]);
  await expect(pregunta).toHaveCount(0);
  await expect(registrar(p)).toBeFocused();
  await registrar(p).click();
  const otra = await conPeticion(p, "POST", POST, () => zona.getByRole("button", { name: "Registrar y reemplazar" }).click());
  expect([otra.status, otra.enviado.currentReconciliationId]).toEqual([201, r.recibido.items[0].id]);
  await expect(zona.getByText("La factura cobró menos que lo cotizado.")).toBeVisible();
  await expect(zona.getByText("Historial de conciliaciones (2)")).toBeVisible();
  const filas = zona.getByRole("table", { name: "Historial de conciliaciones" }).getByRole("row");
  await expect(filas.nth(1)).toContainText(/250\.000.*Vigente/);
  await expect(filas.nth(2)).toContainText(/300\.000.*Anterior/);
  await capturar(p, info, "historial", zona);

  // Vive en su tarjeta: Datos comerciales sigue igual.
  await p.locator("#detalle-tab-comercial").click();
  await expect(p.locator("#detalle-panel-comercial").getByText(/40\.000\.000/).first()).toBeVisible();
  await expect(p.locator("#detalle-panel-comercial").getByText(/250\.000|onciliaci/)).toHaveCount(0);
});

test("HU15313 vacío, cero o un texto raro no se envían y el foco queda en el campo", async ({ paginaComo }) => {
  const { t } = await crearAprobado();
  const p = await paginaComo("superA");
  await abrir(p, t);
  for (const [valor, mensaje] of [["", "Escribe el valor de la factura."], ["0", "El valor debe ser mayor que cero."], ["12abc", "No se reconoce el valor. Escribe solo pesos enteros."]]) {
    await campo(p).fill(valor);
    expect.soft(await escrituras(p, () => registrar(p).click(), "/reconciliations"), valor).toEqual([]);
    await expect.soft(conciliacion(p).getByText(mensaje).filter({ visible: true }).first(), valor).toBeVisible();
    await expect.soft(campo(p), valor).toBeFocused();
  }
});

test("HU15313 AC2 no se ofrece si no está aprobado, sin el valor del organismo o a quien no es Super Admin", async ({ paginaComo }, info) => {
  const borrador = crearTramite();
  await llamar("gestor", "POST", rutaCotizacion(borrador.id), { currentQuoteId: null });
  const p = await paginaComo("superA");
  await abrirDetalle(p, borrador);
  await p.waitForLoadState("networkidle");
  await expect(conciliacion(p)).toHaveCount(0);

  const sinOrganismo = await crearAprobado({ vehiculo: { clase: "CLASE INVENTADA" } });
  await abrir(p, sinOrganismo.t);
  await expect(conciliacion(p).getByText("No se puede conciliar: la cotización no tiene el valor del organismo.")).toBeVisible();
  await expect(campo(p)).toHaveCount(0);
  await capturar(p, info, "sin-organismo", conciliacion(p));

  const { t, cotizacion } = await crearAprobado();
  await conciliar(t, cotizacion.id, 300_000);
  for (const rol of ["gestor", "consulta"] as const) {
    const q = await paginaComo(rol);
    const pedidas: string[] = [];
    q.on("request", (r) => r.url().includes("reconciliation") && pedidas.push(r.url()));
    await abrirDetalle(q, t);
    await expect(tarjeta(q).getByText(/Factura \$\s300\.000\. Diferencia/), rol).toBeVisible();
    await expect(conciliacion(q), rol).toHaveCount(0);
    await capturar(q, info, rol, tarjeta(q));
    expect(pedidas, rol).toEqual([]);
  }
});

test("HU15313 dos pestañas a la vez: la segunda ve el conflicto, los datos nuevos y puede registrar", async ({ paginaComo }, info) => {
  const { t } = await crearAprobado();
  const [a, b] = [await paginaComo("superA"), await paginaComo("superB")];
  await abrir(a, t);
  await abrir(b, t);
  await campo(a).fill("300000");
  expect((await conPeticion(a, "POST", POST, () => registrar(a).click())).status).toBe(201);
  await campo(b).fill("310000");
  const choque = await conPeticion(b, "POST", POST, () => registrar(b).click());
  expect(`${choque.status} ${choque.recibido.error}`).toBe("409 conflicto_concurrencia");
  await expect(conciliacion(b).getByText("La cotización o la conciliación cambió mientras tanto. Revisa los datos y vuelve a registrar.").filter({ visible: true }).first()).toBeVisible();
  await expect(conciliacion(b).getByText("Historial de conciliaciones (1)")).toBeVisible();
  await expect(conciliacion(b).getByText("$ 300.000").first()).toBeVisible();
  await capturar(b, info, "conflicto", conciliacion(b));
  await registrar(b).click();
  expect((await conPeticion(b, "POST", POST, () => conciliacion(b).getByRole("button", { name: "Registrar y reemplazar" }).click())).status).toBe(201);
  await expect(conciliacion(b).getByText("Historial de conciliaciones (2)")).toBeVisible();
});

test("HU15313 tras volver a borrador y recotizar, la comparación deja de valer; en borrador solo se lee", async ({ paginaComo }, info) => {
  const { t, cotizacion } = await crearAprobado();
  await conciliar(t, cotizacion.id, 300_000);
  ponerEstado(t.id, "borrador");
  expect((await llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: cotizacion.id })).status).toBe(200);
  const p = await paginaComo("superA");
  await abrir(p, t);
  await expect(conciliacion(p).getByText("La última conciliación corresponde a una cotización anterior.")).toBeVisible();
  await expect(campo(p)).toHaveCount(0);
  await expect(tarjeta(p).getByText(/Estimación hasta conciliar\. La última conciliación corresponde a una cotización anterior\./)).toBeVisible();
  await capturar(p, info, "borrador", conciliacion(p));
  ponerEstado(t.id, "aprobado");
  await abrir(p, t);
  await expect(conciliacion(p).getByText("De otra cotización").filter({ visible: true })).toBeVisible();
  await expect(campo(p)).toBeVisible();
});

test("HU15313 entrar con Tab a la factura ya escrita y escribir la reemplaza", async ({ paginaComo }) => {
  const { t } = await crearAprobado();
  const p = await paginaComo("superA");
  await abrir(p, t);
  await campo(p).click();
  await p.keyboard.type(String(MONTOS.organismo));
  await p.keyboard.press("Tab");
  await expect(campo(p)).toHaveValue(/279\.000/);
  await p.keyboard.press("Shift+Tab");
  await expect(campo(p)).toBeFocused();
  await p.keyboard.type("305000");
  const r = await conPeticion(p, "POST", POST, () => p.keyboard.press("Enter"));
  expect([r.status, r.enviado.invoiceAmountCop]).toEqual([201, 305_000]);
});
