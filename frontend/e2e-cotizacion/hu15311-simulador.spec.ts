import type { Page } from "playwright/test";
import { expect, test } from "./base";
import { sql } from "./db";
import { ponerPersona } from "./escenarios";
import { abrirSimulador, llenar, PANTALLA, ponerCaso, resultado, simular, simularEnPantalla } from "./simulador";
import { empresaPropia, MONTOS, pesos, sembrarTarifas, tipo } from "./tramites";
import { capturar, escrituras } from "./ui";

let gestora = "";
test.beforeAll(async () => {
  await sembrarTarifas();
  gestora = sql(`SELECT legal_name FROM identity.tenants WHERE id = '${empresaPropia()}'`)[0][0];
});

const POST = "/quote-simulations";
const venta = (p: Page) => p.locator("#sim-venta");

test("HU15311 AC1 simula un traspaso; placa y documentos no salen del formulario", async ({ paginaComo }, info) => {
  const c = ponerCaso({ multas: [{ numero: "S-1", valor: 500_000 }], demoraRuntMs: 1500 });
  ponerPersona(c.comprador, [{ numero: "S-1", valor: 500_000 }]);
  const p = await paginaComo("superA");
  const consola: string[] = [];
  const urls: string[] = [];
  p.on("console", (m) => consola.push(m.text()));
  p.on("request", (r) => urls.push(r.url()));
  await abrirSimulador(p);
  await expect(p.getByText("Aún no hay simulación.")).toBeVisible();
  await expect(p.getByLabel(/VIN/)).toHaveCount(0);
  await llenar(p, { placa: c.placa, gestora, venta: "30000000", vendedor: c.vendedor, comprador: c.comprador });
  await capturar(p, info, "lleno");
  const antes = sql("SELECT count(*) FROM tramites.procedure_instances")[0][0];
  const espera = simularEnPantalla(p);
  await expect(p.getByText("Consultando RUNT, avalúo y comparendos. Puede tardar hasta un minuto.")).toBeVisible();
  await expect(p.getByRole("button", { name: "Simulando…" })).toBeVisible();
  await capturar(p, info, "espera");
  const r = await espera;
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(r.enviado).toEqual({
    plate: c.placa, procedureTypeId: tipo("TRASPASO_STANDARD"), companyTenantId: empresaPropia(), saleCop: 30_000_000, sellerIsNaturalPerson: true,
    buyerDocument: { type: "CC", number: c.comprador }, sellerDocument: { type: "CC", number: c.vendedor },
  });
  const total = MONTOS.organismo + 380_000 + MONTOS.servicio + MONTOS.soat + 500_000;
  const zona = resultado(p);
  await expect(zona.getByText(pesos(total), { exact: true })).toBeVisible();
  for (const texto of ["Simulación. No crea trámite ni guarda la cotización.", "Comprador: 1 comparendo por $ 500.000", "Simulado el"])
    await expect(zona.getByText(texto)).toBeVisible();
  await expect(zona.getByText(/conciliar/)).toHaveCount(0);
  await expect(p.getByRole("heading", { name: "Resultado de la simulación" })).toBeFocused();
  await capturar(p, info, "resultado", zona);
  expect(sql("SELECT count(*) FROM tramites.procedure_instances")[0][0]).toBe(antes);

  const guardado = await p.evaluate(() => JSON.stringify([{ ...localStorage }, { ...sessionStorage }, document.cookie, document.title, history.state, location.href]));
  const bases = await p.evaluate(async () => (await indexedDB.databases()).map((b) => b.name));
  for (const dato of [c.placa, c.comprador, c.vendedor]) {
    expect.soft(guardado, "almacenamiento, título y dirección").not.toContain(dato);
    expect.soft(consola.join("\n"), "consola").not.toContain(dato);
    expect.soft(urls.filter((u) => u.includes(dato)), "direcciones pedidas").toEqual([]);
    expect.soft(await zona.innerText(), "resultado").not.toContain(dato);
  }
  await info.attach("indexedDB", { body: JSON.stringify(bases) });

  await venta(p).click();
  await p.keyboard.type("50000000");
  await expect(p.getByText("Cambiaste los datos. Vuelve a simular para actualizar el resultado.")).toBeVisible();
  await p.getByRole("button", { name: "Limpiar" }).click();
  await expect(p.locator("#sim-placa")).toHaveValue("");
  await expect(p.locator("#sim-placa")).toBeFocused();
  await expect(resultado(p)).toHaveCount(0);
});

test("HU15311 AC2 sin placa o con un VIN no envía nada, lo explica y lleva el foco al campo", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirSimulador(p);
  const enviar = () => escrituras(p, () => p.locator("#sim-simular").click(), POST);
  expect(await enviar()).toEqual([]);
  await expect(p.locator("#sim-placa-error")).toHaveText("La simulación requiere placa.");
  await expect(p.locator("#sim-placa")).toBeFocused();
  await expect(p.getByText("Elige un tipo de trámite.")).toBeVisible();
  await expect(p.getByText("Elige una gestora.")).toBeVisible();
  await capturar(p, info, "sin-datos");
  await llenar(p, { placa: "9FKPRUEBA00000001", tipo: "Matrícula inicial", gestora });
  await expect(p.getByText("Solo se puede simular una matrícula si el vehículo ya tiene placa.")).toBeVisible();
  expect(await enviar()).toEqual([]);
  await expect(p.locator("#sim-placa-error")).toHaveText("Eso parece un VIN. La simulación requiere placa.");
  await capturar(p, info, "vin");
  await p.locator("#sim-placa").fill("");
  expect(await enviar(), "matrícula sin placa").toEqual([]);
  await expect(p.locator("#sim-placa-error")).toHaveText("La simulación requiere placa.");
  await expect(resultado(p)).toHaveCount(0);
});

test("HU15311 AC2 quien no es Super Admin no ve el simulador, tampoco sin sesión", async ({ paginaComo, browser }, info) => {
  for (const rol of ["gestor", "consulta"] as const) {
    const p = await paginaComo(rol);
    await p.goto(PANTALLA);
    await p.waitForTimeout(4000);
    await capturar(p, info, rol);
    await expect.soft(p.locator("#sim-simular"), rol).toHaveCount(0);
    await expect.soft(p.getByText("Aún no hay simulación."), rol).toHaveCount(0);
  }
  const ctx = await browser.newContext();
  const p = await ctx.newPage();
  await p.goto(PANTALLA);
  await expect(p).toHaveURL(/\/(login|403)$/);
  await expect(p.locator("#sim-simular")).toHaveCount(0);
  await ctx.close();
});

test("HU15311 fuera de Traspaso no se pide venta ni vendedor, y cambiar de familia quita esos datos", async ({ paginaComo }, info) => {
  const c = ponerCaso({ multas: [{ numero: "P-1", valor: 70_000 }] });
  const p = await paginaComo("superA");
  await abrirSimulador(p);
  await llenar(p, { placa: c.placa, gestora, venta: "30000000", vendedor: c.vendedor, comprador: c.comprador });
  await p.locator("#sim-tipo").click();
  await p.locator("#sim-tipo").fill("Cambio de color");
  await p.getByRole("option", { name: /Cambio de color/ }).first().click();
  await expect(p.getByText("Quitamos los datos que no corresponden a este trámite. Revisa el formulario antes de simular.")).toBeVisible();
  await expect(venta(p)).toHaveCount(0);
  await expect(p.getByRole("group", { name: "Documento del vendedor" })).toHaveCount(0);
  await expect(p.getByRole("group", { name: "Documento del propietario" })).toBeVisible();
  await expect(p.locator("#sim-docPropietarioNumero")).toHaveValue("");
  await p.locator("#sim-docPropietarioTipo").selectOption("CC");
  await p.locator("#sim-docPropietarioNumero").fill(c.comprador);
  const r = await simularEnPantalla(p);
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(r.enviado).toEqual({ plate: c.placa, procedureTypeId: tipo("CAMBIO_COLOR"), companyTenantId: empresaPropia(), buyerDocument: { type: "CC", number: c.comprador } });
  await expect(resultado(p).getByText("Propietario: sin comparendos")).toBeVisible();
  await expect(resultado(p).getByText("Vendedor: no aplica")).toBeVisible();
  await expect(resultado(p).getByText(/Comprador/)).toHaveCount(0);
  await capturar(p, info, "otros", resultado(p));
});

test("HU15311 los rubros sin dato se ven No disponible, con su motivo, y un vehículo inexistente se explica", async ({ paginaComo }, info) => {
  const c = ponerCaso();
  const p = await paginaComo("superA");
  await abrirSimulador(p);
  await llenar(p, { placa: c.placa, gestora });
  expect((await simularEnPantalla(p)).status).toBe(200);
  await expect(resultado(p).getByText("No disponible", { exact: true })).toHaveCount(2);
  await expect(resultado(p).getByText(/^No incluye: .*Comparendos/)).toBeVisible();
  await expect(resultado(p).getByText(/^\$\s0$/)).toHaveCount(0);
  await capturar(p, info, "parcial", resultado(p));
  await p.locator("#sim-placa").fill(ponerCaso({ runt: "no_existe" }).placa);
  expect((await simularEnPantalla(p)).status).toBe(422);
  await expect(p.getByText("El vehículo no aparece en el RUNT. No se puede simular.")).toBeVisible();
  await expect(resultado(p)).toHaveCount(0);
  await capturar(p, info, "no-existe");
});

test("HU15311 al volver con Atrás la pantalla está vacía", async ({ paginaComo }) => {
  const c = ponerCaso();
  const p = await paginaComo("superA");
  const vacia = async (como: string) => {
    await expect(p.locator("#sim-placa"), como).toHaveValue("", { timeout: 60_000 });
    await expect(resultado(p), como).toHaveCount(0);
    expect(await p.locator("main").innerText(), como).not.toContain(c.comprador);
  };
  for (const [como, salir] of [
    ["otra dirección", () => p.goto("/login?salida=1")],
    ["enlace de la aplicación", () => p.getByRole("button", { name: "Volver al inicio" }).click()],
  ] as const) {
    await abrirSimulador(p);
    await llenar(p, { placa: c.placa, gestora, venta: "30000000", vendedor: c.vendedor, comprador: c.comprador });
    expect((await simularEnPantalla(p)).status).toBe(200);
    await expect(resultado(p)).toBeVisible();
    await salir();
    await expect(p).not.toHaveURL(new RegExp(PANTALLA));
    await p.goBack();
    await expect(p).toHaveURL(new RegExp(PANTALLA));
    await vacia(como);
  }
});

test("HU15311 entrar con Tab al valor de venta y escribir lo reemplaza", async ({ paginaComo }) => {
  const c = ponerCaso();
  const p = await paginaComo("superA");
  await abrirSimulador(p);
  await llenar(p, { placa: c.placa, gestora, venta: "30000000" });
  await p.locator("#sim-gestora").focus();
  await expect(venta(p)).toHaveValue(/30\.000\.000/);
  await p.keyboard.press("Tab");
  await expect(venta(p)).toBeFocused();
  await p.keyboard.type("45000000");
  await p.keyboard.press("Tab");
  await expect(venta(p)).toHaveValue(/^\$?\s?45\.000\.000$/);
  expect((await simularEnPantalla(p)).enviado.saleCop).toBe(45_000_000);
});

test("HU15311 y HU15310 al agotar las simulaciones de la hora, el 429 real bloquea el botón y dice cuánto falta", async ({ paginaComo }, info) => {
  const c = ponerCaso();
  const cuerpo = { plate: c.placa, procedureTypeId: tipo("CAMBIO_COLOR"), companyTenantId: empresaPropia() };
  const estados: number[] = [];
  let ultimo = await simular(cuerpo, "superC");
  while (ultimo.status === 200 && estados.push(200) < 40) ultimo = await simular(cuerpo, "superC");
  // El tope del repo es de 30 por usuario y hora. En la misma hora sin reiniciar la API, ya estaría agotado.
  expect(estados.length, "reinicia core-api si ya se corrió en esta hora").toBe(30);
  expect(`${ultimo.status} ${ultimo.json.error}`).toBe("429 limite_cotizaciones");
  expect(ultimo.json.retryAfterSeconds).toBeGreaterThan(3000);
  expect((await simular(cuerpo, "superA")).status, "el límite es de cada usuario").toBe(200);

  const p = await paginaComo("superC");
  await abrirSimulador(p);
  await llenar(p, { placa: c.placa, tipo: "Cambio de color", gestora });
  expect((await simularEnPantalla(p)).status).toBe(429);
  await expect(p.locator("#sim-aviso")).toHaveText(/Llegaste al límite de simulaciones\. Inténtalo de nuevo en (5\d|60) minutos\./);
  await expect(p.locator("#sim-simular")).toHaveAttribute("aria-disabled", "true");
  await capturar(p, info, "limite");
  expect(await escrituras(p, () => p.locator("#sim-simular").click({ force: true }), POST)).toEqual([]);
  await p.locator("#sim-placa").focus();
  expect(await escrituras(p, () => p.keyboard.press("Enter"), POST), "tampoco con Enter").toEqual([]);
});
