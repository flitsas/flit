import { llamar } from "./api";
import { expect, test } from "./base";
import { OT } from "./entorno";
import { capturar, conPeticion, elegir } from "./ui";

const RUTA = "/admin/plataforma/clases-tarifario";

test("HU15291 crea, edita, desactiva y reactiva una clase, y se conserva al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(RUTA);
  await p.getByRole("button", { name: "Nueva clase" }).click();
  await p.locator("#clase-codigo").fill("E2ECAMION");
  await p.locator("#clase-nombre").fill("Camión de prueba");
  const alta = await conPeticion(p, "POST", /vehicle-tariff-classes$/, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(alta.status, JSON.stringify(alta)).toBe(201);
  await expect(p.getByText("Clase guardada.").first()).toBeVisible();

  await p.reload();
  const fila = p.getByRole("row").filter({ hasText: "E2ECAMION" });
  await expect(fila).toContainText("Camión de prueba");
  await p.getByRole("button", { name: "Editar clase E2ECAMION" }).click();
  await p.locator("#clase-nombre").fill("Camión editado");
  const edicion = await conPeticion(p, "PATCH", /vehicle-tariff-classes\//, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(edicion.status, JSON.stringify(edicion)).toBe(200);
  await expect(fila).toContainText("Camión editado");

  await p.getByRole("button", { name: "Desactivar clase E2ECAMION" }).click();
  await capturar(p, info, "desactivar");
  await p.getByRole("dialog").getByRole("button", { name: /Desactivar/ }).click();
  await expect(p.getByRole("button", { name: "Reactivar clase E2ECAMION" })).toBeVisible();
  await p.reload();
  await expect(fila).toContainText("Inactiva");
  await p.getByRole("button", { name: "Reactivar clase E2ECAMION" }).click();
  await p.getByRole("dialog").getByRole("button", { name: /Reactivar/ }).click();
  await expect(p.getByRole("button", { name: "Desactivar clase E2ECAMION" })).toBeVisible();
  await capturar(p, info, "final");
});

test("HU15291 rechaza un código repetido y uno prohibido con su mensaje", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(RUTA);
  await p.getByRole("button", { name: "Nueva clase" }).click();
  await p.locator("#clase-codigo").fill("CARRO");
  await p.locator("#clase-nombre").fill("Repetida");
  const r = await conPeticion(p, "POST", /vehicle-tariff-classes$/, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(r.status, JSON.stringify(r)).toBe(409);
  await expect(p.getByRole("dialog").getByRole("alert").first()).toBeVisible();
  await capturar(p, info, "repetido");
  await p.locator("#clase-codigo").fill("CAR");
  await p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click();
  await expect(p.getByRole("dialog").getByRole("alert").first()).toBeVisible();
  await capturar(p, info, "prohibido");
  expect((await llamar("superA", "POST", "/api/v1/admin/plataforma/vehicle-tariff-classes", { code: "CAR", name: "x" })).status).toBe(422);
});

test("HU15291 mapeo RUNT: se guarda normalizado y sigue al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(RUTA);
  await p.getByRole("tab", { name: "Mapeos RUNT" }).click();
  await p.getByRole("button", { name: "Nuevo mapeo RUNT" }).click();
  await p.locator("#mapeo-clave").fill("e2e  camión  ligero");
  await elegir(p.locator("#mapeo-canonica"), "CARRO");
  const r = await conPeticion(p, "PUT", /runt-vehicle-class-maps$/, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(r.status, JSON.stringify(r)).toBe(200);
  await p.reload();
  await p.getByRole("tab", { name: "Mapeos RUNT" }).click();
  await p.getByRole("button", { name: "Filtrar por Clase RUNT" }).or(p.getByRole("button", { name: /Filtrar/ }).first()).first().click();
  await p.getByRole("textbox", { name: /contiene/ }).fill("E2E");
  await p.getByRole("button", { name: "Aplicar" }).click();
  await expect(p.getByRole("row").filter({ hasText: "E2E CAMION LIGERO" })).toContainText("CARRO");
  await capturar(p, info, "mapeo-runt");
});

test("HU15291 mapeo por organismo: se guarda y sigue al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(RUTA);
  await p.getByRole("tab", { name: "Mapeos por organismo" }).click();
  await elegir(p.getByRole("combobox", { name: "Organismo" }), /sabaneta/i);
  await p.getByRole("button", { name: /^Nuevo mapeo/ }).click();
  await p.locator("#mapeo-clave").fill("E2E Particular");
  await elegir(p.locator("#mapeo-canonica"), "MOTO");
  const r = await conPeticion(p, "PUT", /vehicle-class-maps$/, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(r.status, JSON.stringify(r)).toBe(200);
  const leido = await llamar("superB", "GET", `/api/v1/admin/transit-offices/${OT.id}/vehicle-class-maps`);
  expect(leido.texto).toContain("E2E PARTICULAR");
  await expect(p.getByRole("row").filter({ hasText: "E2E PARTICULAR" })).toContainText(/MOTO/);
  await capturar(p, info, "mapeo-ot");
});
