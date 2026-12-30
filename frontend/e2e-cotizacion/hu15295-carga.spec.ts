import { llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { OT, OT2 } from "./entorno";
import { excelLibro, excelUnaHoja } from "./excel";
import { abrirTarifario, confirmar, FILAS, filaDe, previsualizar } from "./tarifario";
import { capturar, conPeticion } from "./ui";

test("HU15295 crea el año, carga el Excel de una hoja, confirma y sigue al recargar", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await p.goto(`/admin/transit-offices/${OT.id}/tarifario`);
  await p.getByRole("button", { name: "Nuevo año" }).first().click();
  await p.getByRole("dialog").getByLabel("Año").fill("2031");
  const anio = await conPeticion(p, "POST", /company-tariff-years$/, () => p.getByRole("button", { name: "Crear año" }).click());
  expect(anio.status, JSON.stringify(anio)).toBe(201);
  await expect(p.getByText("Año 2031 creado.").first()).toBeVisible();
  await expect(p.getByLabel("Año tarifario")).toHaveValue("2031");

  const previa = await previsualizar(p, excelUnaHoja("una-hoja.xlsx", OT.codigo, 2031, FILAS));
  expect(previa.status, JSON.stringify(previa.recibido)).toBeLessThan(300);
  expect(previa.recibido).toMatchObject({ rowCount: 4, insertedCount: 4, sourceFormat: "single_sheet", status: "preview" });
  await expect(p.getByRole("heading", { name: /Vista previa/ })).toBeVisible();
  await capturar(p, info, "vista-previa");
  // Previsualizar no toca el tarifario vigente.
  expect((await llamar("superB", "GET", rutaTarifario(OT.id, 2031))).json.items).toHaveLength(0);

  const carga = await confirmar(p);
  expect(carga.status, JSON.stringify(carga.recibido)).toBe(200);
  await expect(p.getByText("Tarifario cargado.").first()).toBeVisible();
  await p.reload();
  await expect(filaDe(p, 2031, "TRASPASO · Fila base · CARRO")).toContainText("279.000");
  await expect(filaDe(p, 2031, "CAMBIO_COLOR · Fila base · CARRO")).toContainText("REVISAR");
  await expect(p.getByText("una-hoja.xlsx").first()).toBeVisible();
  await expect(p.getByText("Confirmada").first()).toBeVisible();
  await capturar(p, info, "tras-recargar");
});

test("HU15295 HU15318 carga el libro: impuesto, cobros adicionales y avisos, y sigue al recargar", async ({ paginaComo }, info) => {
  await llamar("superA", "POST", "/api/v1/admin/plataforma/company-tariff-years", { year: 2032 });
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, 2032);
  const previa = await previsualizar(p, excelLibro("libro.xlsx", OT.codigo, 2032, FILAS, [
    { concepto: "Parqueadero", valor: 15_000 },
    { concepto: "Estampilla", tipo: "Porcentaje del avalúo", valor: 0.015, clase: "CARRO" },
    { concepto: "Paz y salvo", aplica: "POR CONFIRMAR", valor: null },
    { concepto: "Retención en la fuente", tipo: "Porcentaje del avalúo", valor: 0.01 },
  ]));
  expect(previa.status, JSON.stringify(previa.recibido)).toBeLessThan(300);
  await info.attach("previa", { body: JSON.stringify(previa.recibido, null, 1), contentType: "application/json" });
  expect(previa.recibido).toMatchObject({ rowCount: 4, sourceFormat: "workbook", additionalChargeCount: 3, taxFlag: { fileValue: "SI", currentValue: false, willChange: true } });
  await p.getByRole("heading", { name: "Qué más trae el archivo" }).scrollIntoViewIfNeeded();
  await capturar(p, info, "que-mas-trae");
  const carga = await confirmar(p);
  expect(carga.status, JSON.stringify(carga.recibido)).toBe(200);
  await p.reload();
  await expect(p.getByRole("switch", { name: /cobra impuesto o semaforización en 2032/ })).toBeChecked();
  const cobros = p.getByRole("table", { name: /Cobros adicionales/ });
  await expect(cobros).toContainText("Parqueadero");
  await expect(cobros).toContainText(/1,5\s?%/);
  await cobros.scrollIntoViewIfNeeded();
  await capturar(p, info, "cobros");
});

test("HU15295 archivo con errores: detalle por celda, código, año y sin filas", async ({ paginaComo }, info) => {
  await llamar("superA", "POST", "/api/v1/admin/plataforma/company-tariff-years", { year: 2033 });
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, 2033);
  const casos: [string, ReturnType<typeof excelUnaHoja>, string, RegExp][] = [
    ["celda", excelUnaHoja("celda.xlsx", OT.codigo, 2033, [{ codigo: "TRASPASO", tipo: "TRASPASO_STANDARD", organismo: "doscientos", total: 10 }]), "celda_invalida", /Hay celdas que no se pueden leer/],
    ["codigo", excelUnaHoja("codigo.xlsx", OT2.codigo, 2033, FILAS), "codigo_ot_no_coincide", /no es el de este organismo/],
    ["anio", excelUnaHoja("anio.xlsx", OT.codigo, 2034, FILAS), "anio_no_coincide", /no coincide con el año seleccionado/],
    ["vacio", excelUnaHoja("vacio.xlsx", OT.codigo, 2033, []), "archivo_sin_filas", /no trae filas/],
    ["repetido", excelUnaHoja("repetido.xlsx", OT.codigo, 2033, [FILAS[0], FILAS[0]]), "grano_duplicado", /repite la misma combinación/],
    ["basura", { ...excelUnaHoja("basura.xlsx", OT.codigo, 2033, []), buffer: Buffer.from("no es un excel") }, "archivo_invalido", /No se pudo leer el archivo/],
  ];
  for (const [nombre, excel, codigo, texto] of casos) {
    const r = await previsualizar(p, excel);
    expect.soft(r.status, `${nombre}: ${JSON.stringify(r.recibido)}`).toBe(422);
    expect.soft(r.recibido?.error, nombre).toBe(codigo);
    await expect.soft(p.getByText(texto).first(), nombre).toBeVisible();
    await capturar(p, info, nombre);
  }
});

test("HU15295 historial: retoma una vista previa sin confirmar y la confirma", async ({ paginaComo }, info) => {
  await llamar("superA", "POST", "/api/v1/admin/plataforma/company-tariff-years", { year: 2035 });
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, 2035);
  const largo = `tarifario-${"nombre-muy-largo-".repeat(8)}.xlsx`;
  expect((await previsualizar(p, excelUnaHoja(largo, OT.codigo, 2035, FILAS))).status).toBeLessThan(300);
  await p.reload();
  await expect(p.getByText("Sin confirmar").first()).toBeVisible();
  await capturar(p, info, "historial");
  await p.getByRole("button", { name: /^Retomar carga de tarifario-/ }).click();
  await expect(p.getByRole("heading", { name: /Vista previa/ })).toBeVisible();
  const r = await confirmar(p);
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  await expect(filaDe(p, 2035, "TRASPASO · Fila base · CARRO")).toBeVisible();
});

test("HU15295 dos Excel seguidos: la segunda vista previa queda desactualizada y la primera no se reconfirma", async ({ paginaComo }, info) => {
  await llamar("superA", "POST", "/api/v1/admin/plataforma/company-tariff-years", { year: 2036 });
  const a = await paginaComo("superA");
  const b = await paginaComo("superB");
  await abrirTarifario(a, OT.id, 2036);
  await abrirTarifario(b, OT.id, 2036);
  const primera = await previsualizar(a, excelUnaHoja("primero.xlsx", OT.codigo, 2036, FILAS));
  await previsualizar(b, excelUnaHoja("segundo.xlsx", OT.codigo, 2036, FILAS.slice(0, 2)));
  expect((await confirmar(a)).status).toBe(200);
  const tarde = await confirmar(b);
  expect(tarde.status, JSON.stringify(tarde.recibido)).toBe(409);
  expect(tarde.recibido.error).toBe("lote_obsoleto");
  await expect(b.getByText(/El tarifario cambió después de esta vista previa/).first()).toBeVisible();
  await capturar(b, info, "desactualizada");
  await b.keyboard.press("Escape");
  await b.reload();
  await expect(b.getByText("Desactualizada").first()).toBeVisible();
  expect((await previsualizar(b, excelUnaHoja("tercero.xlsx", OT.codigo, 2036, FILAS.slice(0, 2)))).recibido).toMatchObject({ retiredCount: 2 });
  expect((await confirmar(b)).status).toBe(200);
  const otra = await llamar("superA", "POST", `${rutaTarifario(OT.id, 2036)}/imports/${primera.recibido.importId}/confirm`);
  expect(`${otra.status} ${otra.json?.error}`).toBe("409 importacion_reemplazada");
  expect((await llamar("superA", "GET", rutaTarifario(OT.id, 2036))).json.items).toHaveLength(2);
});
