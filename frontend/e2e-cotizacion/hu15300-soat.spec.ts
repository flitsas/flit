import type { Page } from "playwright/test";
import { crearAnio, llamar } from "./api";
import { expect, test } from "./base";
import { capturar, conPeticion, escrituras, pegar, escribir } from "./ui";

const RUTA = "/admin/plataforma/tarifas-soat";
const ANIO = 2071;
const RUTA_API = `/api/v1/admin/plataforma/soat-renewal-tariffs/${ANIO}`;

test.beforeAll(() => crearAnio(ANIO));

async function crearTramo(p: Page, codigo: string, nombre: string, desde: string, hasta: string | null) {
  await p.getByRole("button", { name: "Nuevo tramo" }).click();
  const d = p.getByRole("dialog");
  await d.getByLabel("Código").fill(codigo);
  await d.getByLabel("Nombre").fill(nombre);
  await d.getByLabel("Desde (cc)").fill(desde);
  if (hasta === null) await d.getByLabel("Sin tope").check();
  else await d.getByLabel("Hasta (cc)").fill(hasta);
  return conPeticion(p, "POST", /soat-displacement-bands$/, () => d.getByRole("button", { name: "Guardar" }).click());
}

const campo = (p: Page, clase: string, tramo: string) => p.getByRole("textbox", { name: new RegExp(`^Valor de ${clase} · .*${tramo}, en pesos$`) });
const guardar = (p: Page) => conPeticion(p, "PUT", /soat-renewal-tariffs\//, () => p.getByRole("button", { name: "Guardar", exact: true }).click());

test("HU15300 crea tramos, rechaza el traslape, carga tarifas y siguen al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(`${RUTA}?year=${ANIO}`);
  await expect(p.getByText("Crea primero los tramos de cilindraje.").first()).toBeVisible({ timeout: 60_000 });
  await p.getByRole("tab", { name: "Tramos" }).click();
  expect((await crearTramo(p, "E2E_A", "Hasta 1500", "0", "1500")).status).toBe(201);
  await expect(p.getByText("Tramo creado.").first()).toBeVisible();
  const cruce = await crearTramo(p, "E2E_B", "Más de 1500", "1500", null);
  expect(`${cruce.status} ${cruce.recibido?.error}`).toBe("422 tramo_traslapado");
  await expect(p.getByRole("dialog").getByText(/El rango se cruza con otro tramo activo/)).toBeVisible();
  await capturar(p, info, "traslape");
  await p.getByRole("dialog").getByLabel("Desde (cc)").fill("1501");
  const ok = await conPeticion(p, "POST", /soat-displacement-bands$/, () => p.getByRole("dialog").getByRole("button", { name: "Guardar" }).click());
  expect(ok.status, JSON.stringify(ok)).toBe(201);

  await p.getByRole("tab", { name: "Tarifas" }).click();
  const carro = campo(p, "CARRO", "Hasta 1500");
  await pegar(p, carro, "279.000,50");
  expect(await escrituras(p, () => p.getByRole("button", { name: "Guardar", exact: true }).click())).toEqual([]);
  await expect(p.getByText("Tiene centavos. Escribe pesos enteros.").first()).toBeVisible();
  await capturar(p, info, "invalido");
  await pegar(p, carro, "450.000,00");
  await escribir(campo(p, "MOTO", "Hasta 1500"), "310000");
  const r = await guardar(p);
  expect(r.status, JSON.stringify(r)).toBe(200);
  expect(r.enviado.items.map((i: { amountCop: number }) => i.amountCop).sort()).toEqual([310_000, 450_000]);
  await expect(p.getByText("Tarifas SOAT guardadas.").first()).toBeVisible();
  // Segundo guardado sin recargar: usa el rowVersion que devolvió el servidor.
  await escribir(carro, "460000");
  const otra = await guardar(p);
  expect(otra.status, JSON.stringify(otra)).toBe(200);
  expect(otra.enviado.items).toHaveLength(1);
  await p.reload();
  await expect(carro).toHaveValue("460.000");
  await capturar(p, info, "guardado");
});

test("HU15300 dos sesiones: 409, se conserva lo escrito, recarga y vuelve a guardar", async ({ paginaComo }, info) => {
  const a = await paginaComo("superA");
  const b = await paginaComo("superB");
  for (const p of [a, b]) await p.goto(`${RUTA}?year=${ANIO}`);
  await escribir(campo(a, "CARRO", "Hasta 1500"), "470000");
  await escribir(campo(b, "CARRO", "Hasta 1500"), "480000");
  expect((await guardar(a)).status).toBe(200);
  const r = await guardar(b);
  expect(`${r.status} ${r.recibido?.error}`).toBe("409 conflicto_concurrencia");
  await expect(b.getByText("Otra persona cambió estas tarifas. Recarga para ver las actuales.")).toBeVisible();
  await expect(campo(b, "CARRO", "Hasta 1500")).toHaveValue("480.000");
  await capturar(b, info, "conflicto");
  await b.getByRole("button", { name: "Recargar", exact: true }).click();
  await expect(b.getByRole("button", { name: "Guardar", exact: true })).toBeVisible();
  await capturar(b, info, "conciliado");
  expect((await guardar(b)).status).toBe(200);
  expect((await llamar("superA", "GET", RUTA_API)).texto).toContain("480000");
});

test("HU15300 un tramo con tarifas no cambia de límites, y se inactiva y reactiva", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(`${RUTA}?year=${ANIO}`);
  await p.getByRole("tab", { name: "Tramos" }).click();
  await p.getByRole("button", { name: "Editar tramo Hasta 1500" }).click();
  const d = p.getByRole("dialog");
  await capturar(p, info, "editar-con-tarifas");
  await d.getByLabel("Nombre").fill("Hasta 1.500 cc");
  const r = await conPeticion(p, "PUT", /soat-displacement-bands\//, () => d.getByRole("button", { name: "Guardar" }).click());
  expect(r.status, JSON.stringify(r)).toBe(200);
  await p.getByRole("button", { name: "Inactivar tramo Hasta 1.500 cc" }).click();
  expect((await conPeticion(p, "PUT", /soat-displacement-bands\//, () => d.getByRole("button", { name: "Inactivar" }).click())).status).toBe(200);
  await p.reload();
  await p.getByRole("tab", { name: "Tramos" }).click();
  await p.getByRole("button", { name: "Reactivar tramo Hasta 1.500 cc" }).click();
  expect((await conPeticion(p, "PUT", /soat-displacement-bands\//, () => d.getByRole("button", { name: "Reactivar" }).click())).status).toBe(200);
  const tramo = (await llamar("superA", "GET", "/api/v1/admin/plataforma/soat-displacement-bands")).json.items.find((t: { code: string }) => t.code === "E2E_A");
  const limites = await llamar("superA", "PUT", `/api/v1/admin/plataforma/soat-displacement-bands/${tramo.id}`, { name: tramo.name, minCc: 0, maxCc: 1400, isActive: true, rowVersion: tramo.rowVersion });
  expect(`${limites.status} ${limites.json?.error}`).toBe("422 tramo_con_tarifas");
});

test("HU15300 con cambios sin guardar: pulsar «Tarifas SOAT» en el menú los conserva y otro enlace pregunta", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(`${RUTA}?year=${ANIO}`);
  await escribir(campo(p, "MOTO", "Más de 1500"), "777000");
  await p.evaluate(() => {
    const a = document.createElement("a");
    a.href = "/admin/plataforma/clases-tarifario";
    a.id = "e2e-salida";
    a.textContent = "salir";
    a.style.cssText = "position:fixed;top:0;left:0;z-index:99999";
    document.body.append(a);
  });
  await p.locator("#e2e-salida").click();
  await expect(p.getByRole("button", { name: "Descartar y salir" })).toBeVisible();
  await capturar(p, info, "aviso");
  await p.getByRole("dialog").getByRole("button", { name: /Seguir/ }).click();
  await expect(campo(p, "MOTO", "Más de 1500")).toHaveValue(/777\.?000/);
  await p.getByRole("button", { name: "Administradores" }).click();
  const propio = p.getByRole("link", { name: "Tarifas SOAT" }).first();
  await expect(propio).toBeVisible();
  await capturar(p, info, "menu");
  await propio.click();
  await p.waitForTimeout(1500);
  await expect(campo(p, "MOTO", "Más de 1500")).toHaveValue(/777\.?000/);
});

test("HU15300 con cambios sin guardar: Salir del menú de cuenta pregunta y, al aceptar, cierra la sesión", async ({ paginaComo }, info) => {
  // Cuenta aparte: cerrar sesión invalida la guardada.
  const p = await paginaComo("salida");
  await p.goto(`${RUTA}?year=${ANIO}`);
  await escribir(campo(p, "MOTO", "Más de 1500"), "888000");
  await p.getByRole("button", { name: "Menú de usuario" }).click();
  const cuenta = p.getByRole("region", { name: "Cuenta" });
  await cuenta.locator(".suite-menu-usuario__pie").locator("a,button").click();
  await p.waitForTimeout(1500);
  await capturar(p, info, "aviso-salir");
  await p.getByRole("button", { name: "Descartar y salir" }).click();
  await p.waitForURL(/\/login/, { timeout: 30_000 });
  await capturar(p, info, "tras-salir");
  await p.goto(`${RUTA}?year=${ANIO}`);
  await p.waitForTimeout(3000);
  await capturar(p, info, "sesion-cerrada");
  expect(new URL(p.url()).pathname).toBe("/login");
});
