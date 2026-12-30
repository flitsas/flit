import { crearAnio, llamar } from "./api";
import { expect, test } from "./base";
import { sql } from "./db";
import { capturar, conPeticion, escrituras, pegar, escribir } from "./ui";

const ANIO = 2081;
const empresa = () => sql("SELECT home_tenant_id FROM identity.users WHERE email = 'e2e.super.a@flit.local'")[0][0];
const api = () => `/api/v1/admin/companies/${empresa()}/flit-service-tariffs/${ANIO}`;

test.beforeAll(() => crearAnio(ANIO));

test.beforeEach(({}, info) => info.setTimeout(150_000));

async function abrir(p: import("playwright/test").Page) {
  await p.goto(`/admin/companies/${empresa()}`);
  await p.getByRole("tab", { name: "Servicio FLIT" }).or(p.getByRole("button", { name: "Servicio FLIT" })).first().click();
  await p.getByLabel("Año tarifario").selectOption(String(ANIO));
  await p.getByRole("region", { name: "Servicio FLIT" }).getByLabel(/Filas por página/).selectOption("50");
}
const guardar = (p: import("playwright/test").Page) =>
  conPeticion(p, "PUT", /flit-service-tariffs\//, () => p.getByRole("region", { name: "Servicio FLIT" }).getByRole("button", { name: "Guardar", exact: true }).click());

test("HU15299 carga valores, 0 es sin costo, retira uno y siguen al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrir(p);
  const traspaso = p.getByRole("textbox", { name: "Valor de Traspaso, en pesos" });
  const color = p.getByRole("textbox", { name: "Valor de Cambio de color, en pesos" });
  await expect(p.getByText(new RegExp(`Aún no hay valores para ${ANIO}`))).toBeVisible();
  await pegar(p, traspaso, "85.000,50");
  expect(await escrituras(p, () => p.getByRole("region", { name: "Servicio FLIT" }).getByRole("button", { name: "Guardar", exact: true }).click())).toEqual([]);
  await pegar(p, traspaso, "85.000,00");
  await escribir(color, "0");
  const r = await guardar(p);
  expect(r.status, JSON.stringify(r)).toBe(200);
  expect(r.enviado.items.map((i: { amountCop: number; rowVersion: null }) => [i.amountCop, i.rowVersion]).sort()).toEqual([[0, null], [85_000, null]]);
  await expect(p.getByText("Valores del servicio FLIT guardados.").first()).toBeVisible();
  await expect(p.getByText("Sin costo").first()).toBeVisible();
  await capturar(p, info, "guardado");
  await color.click();
  await color.press("ControlOrMeta+a");
  await color.press("Delete");
  const retiro = await guardar(p);
  expect(retiro.status, JSON.stringify(retiro)).toBe(200);
  expect(retiro.enviado.items).toMatchObject([{ amountCop: null }]);
  await p.reload();
  await abrir(p);
  await expect(traspaso).toHaveValue("85.000");
  await expect(color).toHaveValue("");
});

test("HU15299 dos sesiones: 409, recarga, y aviso al salir con cambios", async ({ paginaComo }, info) => {
  const p = await paginaComo("superB");
  await abrir(p);
  const traspaso = p.getByRole("textbox", { name: "Valor de Traspaso, en pesos" });
  await escribir(traspaso, "90000");
  // Cambiar de pestaña y volver conserva lo escrito.
  await p.getByRole("tab", { name: "Mandatarios" }).click();
  await p.getByRole("tab", { name: "Servicio FLIT" }).click();
  await expect(traspaso).toHaveValue(/90\.?000/);
  const actual = (await llamar("superA", "GET", api())).json.items.find((i: { code: string }) => i.code === "TRASPASO_STANDARD");
  expect((await llamar("superA", "PUT", api(), { items: [{ procedureTypeId: actual.procedureTypeId, amountCop: 86_000, rowVersion: actual.rowVersion }] })).status).toBe(200);
  const r = await guardar(p);
  expect(`${r.status} ${r.recibido?.error}`).toBe("409 conflicto_concurrencia");
  await expect(p.getByText("Otra persona cambió estos valores. Recarga para ver los actuales.")).toBeVisible();
  await expect(traspaso).toHaveValue("90.000");
  await capturar(p, info, "conflicto");
  await p.getByRole("button", { name: "Recargar", exact: true }).click();
  await expect(p.getByRole("region", { name: "Servicio FLIT" }).getByRole("button", { name: "Guardar", exact: true })).toBeVisible();
  await capturar(p, info, "conciliado");
  const otro = (await p.getByLabel("Año tarifario").locator("option").allTextContents()).find((a) => a.trim() !== String(ANIO))!;
  await p.getByLabel("Año tarifario").selectOption(otro.trim());
  await expect(p.getByRole("button", { name: "Descartar y cambiar" })).toBeVisible();
  await p.getByRole("dialog").getByRole("button", { name: /Seguir/ }).click();
  await expect(p.getByLabel("Año tarifario")).toHaveValue(String(ANIO));
  await p.getByText("Volver al listado").click();
  await expect(p.getByRole("button", { name: "Descartar y salir" })).toBeVisible();
  await capturar(p, info, "aviso-salida");
  await p.getByRole("dialog").getByRole("button", { name: /Seguir/ }).click();
  await expect(traspaso).toHaveValue("90.000");
  expect((await guardar(p)).status).toBe(200);
  await p.getByText("Volver al listado").click();
  await p.waitForURL(/\/admin\/companies$/);
});
