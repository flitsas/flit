import { llamar } from "./api";
import { expect, test } from "./base";
import { llamadas, ponerPersona } from "./escenarios";
import {
  abrirDetalle, abrirResumen, COLOR_ORGANISMO, cotizarEnPantalla, crearTramite, empresaPropia, MONTOS, panel, pesos, ponerOrganismo, ponerServicio, rubro, rutaCotizacion, sembrarTarifas, sumar, tarjeta,
} from "./tramites";
import { capturar } from "./ui";

test.beforeAll(async () => {
  await sembrarTarifas();
  await ponerOrganismo(210_000, "SI", [{ codigo: "MATRICULA_INICIAL", tipo: "MATRICULA_NUEVA", organismo: 350_000, runt: 50_000 }]);
  await ponerServicio(empresaPropia(), "CAMBIO_COLOR", 90_000);
  await ponerServicio(empresaPropia(), "MATRICULA_NUEVA", 200_000);
});
test.afterAll(() => ponerOrganismo());

test("HU15304 un trámite de Otros se cotiza sin retención y con los comparendos del propietario", async ({ paginaComo }, info) => {
  const t = crearTramite({ tipo: "CAMBIO_COLOR", venta: null });
  ponerPersona(t.comprador, [{ numero: "O-1", valor: 60_000 }]);
  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  const r = await cotizarEnPantalla(p, tarjeta(p));
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  const total = COLOR_ORGANISMO + 90_000 + MONTOS.soat + 60_000;
  expect([r.recibido.totalCop, sumar(r.recibido)]).toEqual([total, total]);
  expect(rubro(r.recibido, "retention")).toMatchObject({ status: "not_applicable", amountCop: null, reasonCode: "no_es_traspaso" });
  await expect(tarjeta(p).getByText(pesos(total), { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByText("No aplica", { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByText("Vendedor: no aplica")).toBeVisible();
  await capturar(p, info, "otros", tarjeta(p));
  await abrirResumen(p, t);
  await expect(panel(p).getByText(pesos(total), { exact: true })).toBeVisible();
  await capturar(p, info, "otros-resumen", panel(p));
  expect(llamadas(t.placa).map((l) => l.metodo), "sin venta no se pide avalúo").not.toContain("ConsultarAvaluos");
});

test("HU15304 una matrícula nueva se cotiza por VIN, con el organismo del trámite", async ({ paginaComo }, info) => {
  const vin = `9FKPRUEBA${String(Date.now()).slice(-8)}`;
  const t = crearTramite({ tipo: "MATRICULA_NUEVA", venta: null, vin, vehiculo: { organismo: undefined, soat: undefined } });
  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  const r = await cotizarEnPantalla(p, tarjeta(p));
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(rubro(r.recibido, "organism")).toMatchObject({ status: "calculated", amountCop: 400_000 });
  expect(rubro(r.recibido, "retention")).toMatchObject({ status: "not_applicable", reasonCode: "no_es_traspaso" });
  expect(rubro(r.recibido, "flit_service")).toMatchObject({ status: "calculated", amountCop: 200_000 });
  expect(rubro(r.recibido, "soat")).toMatchObject({ status: "unavailable", amountCop: null });
  expect([r.recibido.totalCop, sumar(r.recibido)]).toEqual([600_000, 600_000]);
  await expect(tarjeta(p).getByText(pesos(600_000), { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByText("Usada").first()).toBeAttached();
  await capturar(p, info, "matricula", tarjeta(p));
  await abrirResumen(p, t);
  await expect(panel(p).getByText(pesos(600_000), { exact: true })).toBeVisible();
  await capturar(p, info, "matricula-resumen", panel(p));
  expect((await llamar("gestor", "GET", rutaCotizacion(t.id))).texto).not.toContain(vin);
});
