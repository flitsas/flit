import { crearAnio, llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { OT } from "./entorno";
import { excelLibro } from "./excel";
import { abrirTarifario, confirmar, FILAS, previsualizar } from "./tarifario";
import { capturar, conPeticion, elegir, escrituras, escribir } from "./ui";

const ANIO = 2051;
test.beforeAll(() => crearAnio(ANIO));

test("HU15318 crea un cobro porcentual con 1,5 y Enter (0.015), lo edita y lo retira", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  await p.getByRole("button", { name: "Nuevo cobro" }).click();
  const d = p.getByRole("dialog");
  await d.getByLabel("Concepto").fill("Estampilla departamental");
  await d.getByLabel("Trámites").fill("Traspaso");
  await elegir(d.getByRole("combobox", { name: "Clase" }), "CARRO");
  await d.getByLabel("Tipo de valor").selectOption({ label: "Porcentaje del avalúo" });
  const pct = d.getByLabel("Porcentaje del avalúo (%)");
  await escribir(pct, "1.000");
  expect.soft(await escrituras(p, () => pct.press("Enter")), "1.000 no se envía").toEqual([]);
  await escribir(pct, "1,5");
  await capturar(p, info, "formulario");
  const alta = await conPeticion(p, "POST", /additional-charges$/, () => pct.press("Enter"));
  expect(alta.status, JSON.stringify(alta)).toBe(201);
  expect(alta.enviado).toMatchObject({ rate: 0.015, amountCop: null, valueType: "PORCENTAJE_AVALUO" });
  await p.reload();
  const tabla = p.getByRole("table", { name: /Cobros adicionales/ });
  await expect(tabla).toContainText("Estampilla departamental");
  await expect(tabla).toContainText(/1,5\s?%/);

  await tabla.getByRole("button", { name: /^Editar cobro/ }).click();
  await d.getByLabel("Tipo de valor").selectOption({ label: "Fijo" });
  await escribir(d.getByLabel("Valor (pesos)"), "45.000,00");
  const edita = await conPeticion(p, "PUT", /additional-charges\//, () => d.getByRole("button", { name: "Guardar" }).click());
  expect(edita.status, JSON.stringify(edita)).toBe(200);
  expect(edita.enviado).toMatchObject({ rate: null, amountCop: 45_000 });
  await expect(tabla).toContainText("45.000");
  // Con la respuesta del PUT se puede volver a escribir sin recargar.
  await tabla.getByRole("button", { name: /^Retirar cobro/ }).click();
  const baja = await conPeticion(p, "DELETE", /additional-charges\//, () => d.getByRole("button", { name: /^Retirar/ }).click());
  expect(baja.status).toBe(204);
  expect((await llamar("superB", "GET", `${rutaTarifario(OT.id, ANIO)}/additional-charges`)).json.items).toHaveLength(0);
});

test("HU15318 cobro repetido, conflicto entre dos sesiones y aviso antes de que el archivo lo cambie", async ({ paginaComo }, info) => {
  const base = `${rutaTarifario(OT.id, ANIO)}/additional-charges`;
  const datos = { concept: "Parqueadero", applies: "SI", proceduresText: "Todos", vehicleTariffClassId: null, valueType: "FIJO", amountCop: 10_000, rate: null, observation: null };
  const creado = await llamar("superA", "POST", base, datos);
  expect(creado.status, creado.texto).toBe(201);
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const d = p.getByRole("dialog");
  await p.getByRole("button", { name: "Nuevo cobro" }).click();
  await d.getByLabel("Concepto").fill("Parqueadero");
  await d.getByLabel("Trámites").fill("Todos");
  await escribir(d.getByLabel("Valor (pesos)"), "1");
  const rep = await conPeticion(p, "POST", /additional-charges$/, () => d.getByRole("button", { name: "Crear cobro" }).click());
  expect(`${rep.status} ${rep.recibido?.error}`).toMatch(/^4(09|22) cobro_duplicado$/);
  await expect(d.getByText("Ya existe un cobro con ese concepto, trámites y clase.")).toBeVisible();
  await d.getByRole("button", { name: "Cancelar" }).click();
  await expect(d.getByText("Tienes cambios sin guardar.")).toBeVisible();
  await d.getByRole("button", { name: "Descartar cambios" }).click();

  await p.getByRole("button", { name: /^Editar cobro/ }).click();
  expect((await llamar("superB", "PUT", `${base}/${creado.json.id}`, { ...datos, amountCop: 11_000, rowVersion: creado.json.rowVersion })).status).toBe(200);
  await escribir(d.getByLabel("Valor (pesos)"), "12000");
  const c = await conPeticion(p, "PUT", /additional-charges\//, () => d.getByRole("button", { name: "Guardar" }).click());
  expect(`${c.status} ${c.recibido?.error}`).toBe("409 conflicto_concurrencia");
  await capturar(p, info, "conflicto");
  await d.getByRole("button", { name: "Cerrar y recargar" }).click();
  await expect(p.getByRole("table", { name: /Cobros adicionales/ })).toContainText("11.000");

  const previa = await previsualizar(p, excelLibro("cambia-cobro.xlsx", OT.codigo, ANIO, FILAS, [{ concepto: "Parqueadero", valor: 20_000 }]));
  expect(previa.recibido.manualChanges, JSON.stringify(previa.recibido)).toHaveLength(1);
  await expect(p.getByText(/Si confirmas, manda el archivo\./)).toBeVisible();
  await capturar(p, info, "aviso-cambio-manual");
  expect((await confirmar(p)).status).toBe(200);
  await expect(p.getByRole("table", { name: /Cobros adicionales/ })).toContainText("20.000");
});

test("HU15318 entrar con Tab al valor de un cobro y escribir lo reemplaza, en pesos y en porcentaje", async ({ paginaComo }) => {
  const base = `${rutaTarifario(OT.id, ANIO)}/additional-charges`;
  const datos = { applies: "SI", proceduresText: "Todos", vehicleTariffClassId: null, observation: null };
  for (const cobro of [{ concept: "Con Tab fijo", valueType: "FIJO", amountCop: 10_000, rate: null }, { concept: "Con Tab porcentaje", valueType: "PORCENTAJE_AVALUO", amountCop: null, rate: 0.015 }])
    expect((await llamar("superA", "POST", base, { ...datos, ...cobro })).status).toBe(201);
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const d = p.getByRole("dialog");
  for (const [concepto, etiqueta, antes, escrito, espera] of [
    ["Con Tab fijo", "Valor (pesos)", /10\.000/, "25000", { amountCop: 25_000, rate: null }],
    ["Con Tab porcentaje", "Porcentaje del avalúo (%)", /1,5/, "2,5", { amountCop: null, rate: 0.025 }],
  ] as const) {
    await p.getByRole("table", { name: /Cobros adicionales/ }).getByRole("button", { name: new RegExp(`^Editar cobro.*${concepto}`) }).click();
    await d.getByLabel("Tipo de valor").focus();
    await expect(d.getByLabel(etiqueta)).toHaveValue(antes);
    await p.keyboard.press("Tab");
    await expect(d.getByLabel(etiqueta)).toBeFocused();
    await p.keyboard.type(escrito);
    const r = await conPeticion(p, "PUT", /additional-charges\//, () => p.keyboard.press("Enter"));
    expect(r.status, JSON.stringify(r)).toBe(200);
    expect(r.enviado).toMatchObject(espera);
    await expect(d).toHaveCount(0);
  }
});
