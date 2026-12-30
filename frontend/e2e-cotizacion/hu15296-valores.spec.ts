import { cargar, crearAnio, llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { OT } from "./entorno";
import { excelUnaHoja } from "./excel";
import { abrirTarifario, FILAS, filaDe } from "./tarifario";
import { capturar, conPeticion, escrituras, pegar, escribir } from "./ui";

const ANIO = 2041;
const TRASPASO = "TRASPASO · Fila base · CARRO";

test.beforeAll(async () => {
  await crearAnio(ANIO);
  expect((await cargar(OT.id, ANIO, excelUnaHoja("base-2041.xlsx", OT.codigo, ANIO, FILAS))).status).toBe(200);
});

test("HU15296 pega 279.000,00 y Enter: envía 279000 y sigue al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  await p.getByRole("button", { name: `Editar ${TRASPASO}` }).click();
  const total = p.getByRole("dialog").getByLabel("TOTAL (pesos)");
  await pegar(p, total, "300.000,00");
  const r = await conPeticion(p, "PUT", /\/rows\//, () => total.press("Enter"));
  expect(r.status, JSON.stringify(r)).toBe(200);
  expect(r.enviado.totalCop).toBe(300_000);
  // El trigger sube row_version: la respuesta debe traer el nuevo para poder volver a guardar sin recargar.
  expect(r.recibido.rowVersion).toBe(r.enviado.rowVersion + 1);
  expect(r.recibido.controlStatus).toBe("REVISAR");
  await expect(p.getByText("Fila actualizada.").first()).toBeVisible();

  await p.getByRole("button", { name: `Editar ${TRASPASO}` }).click();
  await pegar(p, total, "279.000,00");
  const segunda = await conPeticion(p, "PUT", /\/rows\//, () => total.press("Enter"));
  expect(segunda.status, JSON.stringify(segunda)).toBe(200);
  expect(segunda.enviado.totalCop).toBe(279_000);
  await p.reload();
  await expect(filaDe(p, ANIO, TRASPASO)).toContainText("279.000");
  await capturar(p, info, "guardado");
});

test("HU15296 entrar con Tab a un importe y escribir otro lo reemplaza, no lo añade al final", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  await p.getByRole("button", { name: `Editar ${TRASPASO}` }).click();
  await p.getByRole("dialog").getByLabel("TARJETA DE OPERACIÓN").click();
  await p.keyboard.press("Tab");
  await p.keyboard.type("51000", { delay: 40 });
  await p.keyboard.press("Tab");
  await capturar(p, info, "tras-escribir");
  await expect(p.getByRole("dialog").getByLabel("TOTAL (pesos)")).toHaveValue("51.000");
});

test("HU15296 279.000,50, dos celdas de Excel y 13 dígitos no envían nada", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  await p.getByRole("button", { name: `Editar ${TRASPASO}` }).click();
  const total = p.getByRole("dialog").getByLabel("TOTAL (pesos)");
  for (const [pegado, texto] of [
    ["279.000,50", "Tiene centavos. Escribe pesos enteros."],
    ["1.000.000.000.000", "El valor máximo es 999.999.999.999."],
  ]) {
    await pegar(p, total, pegado);
    expect.soft(await escrituras(p, () => total.press("Enter")), pegado).toEqual([]);
    await expect.soft(p.getByRole("dialog").getByText(texto)).toBeVisible();
    await capturar(p, info, pegado);
  }
  await pegar(p, total, "279.000");
  await pegar(p, total, "279.000\t310.000");
  await expect.soft(p.getByRole("dialog").getByText(/No se reconoce el valor/)).toBeVisible();
  await expect.soft(total).toHaveValue("279.000");
  await capturar(p, info, "dos-celdas");
});

test("HU15296 corregir un TOTAL en 0 vuelve cotizable la fila y lo dice", async ({ paginaComo }) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const total = p.getByRole("dialog").getByLabel("TOTAL (pesos)");
  const guardar = async (valor: string) => {
    await p.getByRole("button", { name: `Editar ${TRASPASO}` }).click();
    await escribir(total, valor);
    return conPeticion(p, "PUT", /\/rows\//, () => total.press("Enter"));
  };
  expect(await guardar("0")).toMatchObject({ status: 200, enviado: { totalCop: 0 }, recibido: { isQuotable: false, controlStatus: "TOTAL EN CERO" } });
  expect(await guardar("279000")).toMatchObject({ status: 200, recibido: { isQuotable: true, controlStatus: "OK" } });
  await expect(p.getByText(/La fila ya se puede usar al cotizar\./).first()).toBeVisible();
});

test("HU15296 marca de impuesto: se guarda, sigue al recargar y un 500 la devuelve a su valor", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const marca = p.getByRole("switch", { name: new RegExp(`cobra impuesto o semaforización en ${ANIO}`) });
  await expect(marca).not.toBeChecked();
  const r = await conPeticion(p, "PUT", /\/settings$/, () => marca.click());
  expect(r.status, JSON.stringify(r)).toBe(200);
  await p.reload();
  await expect(marca).toBeChecked();
  await p.route(/\/settings$/, (ruta) => ruta.fulfill({ status: 500, json: { error: "x" } }));
  await marca.click();
  await expect(p.getByText("No se pudo guardar la marca de impuesto. Inténtalo de nuevo.")).toBeVisible();
  await expect(marca).toBeChecked();
  await expect(marca).toBeFocused();
  await capturar(p, info, "fallo");
});

test("HU15296 dos sesiones editan la misma fila: la segunda recibe 409 y puede recargar", async ({ paginaComo }, info) => {
  const a = await paginaComo("superA");
  const b = await paginaComo("superB");
  const moto = "TRASPASO · Fila base · MOTO";
  for (const p of [a, b]) {
    await abrirTarifario(p, OT.id, ANIO);
    await p.getByRole("button", { name: `Editar ${moto}` }).click();
  }
  await escribir(a.getByRole("dialog").getByLabel("TOTAL (pesos)"), "161000");
  const primera = await conPeticion(a, "PUT", /\/rows\//, () => a.getByRole("button", { name: "Guardar", exact: true }).click());
  expect(primera).toMatchObject({ status: 200, enviado: { totalCop: 161_000 } });
  await escribir(b.getByRole("dialog").getByLabel("TOTAL (pesos)"), "162000");
  const r = await conPeticion(b, "PUT", /\/rows\//, () => b.getByRole("button", { name: "Guardar", exact: true }).click());
  expect(`${r.status} ${r.recibido?.error}`).toBe("409 conflicto_concurrencia");
  await expect(b.getByText("Otra persona cambió esta fila. Recarga para ver los datos actuales.")).toBeVisible();
  await capturar(b, info, "conflicto");
  await b.getByRole("button", { name: "Cerrar y recargar" }).click();
  await expect(filaDe(b, ANIO, moto)).toContainText("161.000");
});

test("HU15296 filtra por la última columna y por texto, y el vacío ofrece limpiar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const tabla = p.getByRole("table", { name: `Filas del tarifario ${ANIO}` });
  const embudos = tabla.getByRole("columnheader").getByRole("button");
  const nombres = await embudos.evaluateAll((bs) => bs.map((b) => b.getAttribute("aria-label")));
  await info.attach("embudos", { body: nombres.join("\n"), contentType: "text/plain" });
  await embudos.first().click();
  await p.keyboard.type("CAMBIO");
  await p.getByRole("button", { name: "Aplicar" }).click();
  await expect(p.getByText("Se muestran 1 de 4.")).toBeVisible();
  await embudos.last().click();
  await capturar(p, info, "ultima-columna");
  await p.keyboard.press("Escape");
  await expect(embudos.last()).toBeFocused();
  await embudos.first().click();
  await p.keyboard.press("ControlOrMeta+a");
  await p.keyboard.type("NOEXISTE");
  await p.getByRole("button", { name: "Aplicar" }).click();
  await expect(p.getByText("Se muestran 0 de 4.")).toBeVisible();
  await capturar(p, info, "vacio-por-filtro");
  await p.getByRole("button", { name: "Limpiar filtros" }).first().click();
  await expect(tabla.getByRole("button", { name: /^Editar / })).toHaveCount(4);
  expect((await llamar("superA", "GET", rutaTarifario(OT.id, ANIO))).json.items).toHaveLength(4);
});
