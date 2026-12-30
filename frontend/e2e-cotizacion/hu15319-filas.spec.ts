import { crearAnio, llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { OT } from "./entorno";
import { excelUnaHoja } from "./excel";
import { abrirTarifario, confirmar, FILAS, filaDe, previsualizar } from "./tarifario";
import { capturar, conPeticion, elegir, escribir } from "./ui";

const ANIO = 2061;
const NOMBRE = "DUPLICADO_PLACAS · Fila base · CARRO";
test.beforeAll(() => crearAnio(ANIO));

test("HU15319 crea una fila a mano, calcula suma y control, la edita dos veces y la retira", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  await p.getByRole("button", { name: "Nueva fila" }).first().click();
  const d = p.getByRole("dialog");
  await elegir(d.getByRole("combobox", { name: /CÓDIGO TRÁMITE/ }), "DUPLICADO_PLACAS");
  await elegir(d.getByRole("combobox", { name: /CLASE/ }), "CARRO");
  await elegir(d.getByRole("combobox", { name: /TIPO EN FLIT/ }), "DUPLICADO_PLACA");
  await escribir(d.getByLabel("DERECHOS DEL ORGANISMO"), "50.000");
  await escribir(d.getByLabel("DERECHOS RUNT"), "0");
  await escribir(d.getByLabel("TOTAL (pesos)"), "50.000,00");
  await capturar(p, info, "formulario");
  const alta = await conPeticion(p, "POST", /\/rows$/, () => d.getByRole("button", { name: "Crear fila" }).click());
  expect(alta.status, JSON.stringify(alta)).toBe(201);
  expect(alta.enviado).toMatchObject({ organismRightsCop: 50_000, runtRightsCop: 0, ministryRightsCop: null, totalCop: 50_000 });
  expect(alta.recibido).toMatchObject({ conceptsSumCop: 50_000, controlStatus: "OK", origin: "manual", isQuotable: true });
  await expect(p.getByText(/Fila creada\./).first()).toBeVisible();
  for (const total of [51_000, 52_000]) {
    await p.getByRole("button", { name: `Editar ${NOMBRE}` }).click();
    await escribir(d.getByLabel("TOTAL (pesos)"), String(total));
    const r = await conPeticion(p, "PUT", /\/rows\//, () => d.getByRole("button", { name: "Guardar" }).click());
    expect(r, JSON.stringify(r)).toMatchObject({ status: 200, enviado: { totalCop: total } });
  }
  await p.reload();
  await expect(filaDe(p, ANIO, NOMBRE)).toContainText("52.000");
  await expect(filaDe(p, ANIO, NOMBRE)).toContainText("REVISAR");
  await p.getByRole("button", { name: `Retirar ${NOMBRE}` }).click();
  const baja = await conPeticion(p, "DELETE", /\/rows\//, () => d.getByRole("button", { name: /^Retirar/ }).click());
  expect(baja.status).toBe(204);
  await expect(p.getByText("Fila retirada.").first()).toBeVisible();
  await p.reload();
  await expect(p.getByText("Este año aún no tiene tarifario.", { exact: false })).toBeVisible();
});

test("HU15319 fila repetida, aviso de cambios manuales en la vista previa y salida con cambios", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  const clases = (await llamar("superA", "GET", "/api/v1/admin/plataforma/vehicle-tariff-classes")).json as { id: string; code: string }[];
  const carro = clases.find((c) => c.code === "CARRO")!.id;
  const manual = await llamar("superA", "POST", `${rutaTarifario(OT.id, ANIO)}/rows`, { templateProcedureCode: "TRASPASO", vehicleTariffClassId: carro, flitTypeRaw: "TRASPASO_STANDARD", variant: null, totalCop: 100_000 });
  expect(manual.status, manual.texto).toBe(201);
  await p.reload();
  await p.getByRole("button", { name: "Nueva fila" }).first().click();
  const d = p.getByRole("dialog");
  await elegir(d.getByRole("combobox", { name: /CÓDIGO TRÁMITE/ }), "TRASPASO");
  await elegir(d.getByRole("combobox", { name: /CLASE/ }), "CARRO");
  await elegir(d.getByRole("combobox", { name: /TIPO EN FLIT/ }), "TRASPASO_STANDARD");
  const rep = await conPeticion(p, "POST", /\/rows$/, () => d.getByRole("button", { name: "Crear fila" }).click());
  expect(`${rep.status} ${rep.recibido?.error}`).toMatch(/^4(09|22) grano_duplicado$/);
  await capturar(p, info, "repetida");
  await p.keyboard.press("Escape");
  await expect(d.getByText("Tienes cambios sin guardar.")).toBeVisible();
  await d.getByRole("button", { name: "Seguir editando" }).click();
  await expect(d.getByRole("combobox", { name: /CLASE/ })).toHaveValue(/CARRO/);
  await d.getByRole("button", { name: "Cancelar" }).click();
  await d.getByRole("button", { name: "Descartar cambios" }).click();
  await expect(d).toBeHidden();

  const previa = await previsualizar(p, excelUnaHoja("pisa-manual.xlsx", OT.codigo, ANIO, FILAS));
  expect(previa.recibido.manualChanges, JSON.stringify(previa.recibido)).toHaveLength(1);
  await expect(p.getByText(/Si confirmas, manda el archivo\./)).toBeVisible();
  await capturar(p, info, "aviso-manual");
  expect((await confirmar(p)).status).toBe(200);
  await expect(filaDe(p, ANIO, "TRASPASO · Fila base · CARRO")).toContainText("279.000");
});
