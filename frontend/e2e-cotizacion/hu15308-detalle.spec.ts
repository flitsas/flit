import { expect, test } from "./base";
import { ponerVehiculo } from "./escenarios";
import { capturar } from "./ui";
import { abrirDetalle, cotizarEnPantalla, crearTramite, MONTOS, pesos, sembrarTarifas, tarjeta } from "./tramites";

test.beforeAll(sembrarTarifas);

test("HU15308 AC1 y AC2 el detalle cotiza y recotiza en su propia tarjeta, hermana de Datos comerciales", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  await expect(tarjeta(p).getByText("Este trámite todavía no tiene cotización.")).toBeVisible();
  await capturar(p, info, "vacio", tarjeta(p));
  const r = await cotizarEnPantalla(p, tarjeta(p));
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  const total = MONTOS.organismo + 400_000 + MONTOS.servicio + MONTOS.soat;
  await expect(tarjeta(p).getByText(pesos(total), { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByText("Estimación hasta conciliar.")).toBeVisible();
  await expect(tarjeta(p).getByText("Usada").first()).toBeAttached();
  await capturar(p, info, "cotizado", tarjeta(p));
  await p.locator("#detalle-tab-comercial").click();
  const comercial = p.locator("#detalle-panel-comercial");
  await expect(comercial.getByText(/40\.000\.000/).first()).toBeVisible();
  await expect(comercial.getByText("Total estimado")).toHaveCount(0);
  await p.locator("#detalle-tab-cotizacion").click();
  await expect(tarjeta(p).getByText(pesos(total), { exact: true })).toBeVisible();
  const otra = await cotizarEnPantalla(p, tarjeta(p));
  expect([otra.status, otra.enviado.currentQuoteId]).toEqual([200, r.recibido.id]);
});

test("HU15308 clase sin equivalencia: el organismo queda No disponible y dice por qué", async ({ paginaComo }, info) => {
  const t = crearTramite();
  ponerVehiculo(t.placa, { clase: "CLASE INVENTADA", organismo: "ORGANISMO INVENTADO", cilindraje: 1300, soat: "vencido", fasecolda: 38_000_000 });
  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  const r = await cotizarEnPantalla(p, tarjeta(p));
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(r.recibido.totalCop).toBe(400_000 + MONTOS.servicio);
  await expect(tarjeta(p).getByText("Sin equivalencia")).toBeVisible();
  await expect(tarjeta(p).getByText("No disponible").first()).toBeVisible();
  await expect(tarjeta(p).getByText(/^No incluye: Organismo de tránsito, Renovación del SOAT\./)).toBeVisible();
  await capturar(p, info, "sin-clase", tarjeta(p));
});
