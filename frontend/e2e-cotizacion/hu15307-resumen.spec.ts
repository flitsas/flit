import { llamar } from "./api";
import { expect, test } from "./base";
import { ponerPersona } from "./escenarios";
import { capturar } from "./ui";
import { abrirResumen, ANIO_ACTUAL, cotizarEnPantalla, crearTramite, MONTOS, panel, pesos, ponerOrganismo, sembrarTarifas } from "./tramites";

test.beforeAll(sembrarTarifas);

test("HU15307 AC1 el Resumen muestra clases, tarifas del año con la usada, desglose y cobros aparte", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  await cotizarEnPantalla(p);
  const zona = panel(p);
  const dato = (termino: string) => zona.locator("dt", { hasText: termino }).locator("xpath=following-sibling::dd[1]");
  await expect(dato("Clase en el RUNT")).toHaveText("AUTOMOVIL");
  await expect(dato("Año de tarifas")).toHaveText(String(ANIO_ACTUAL));
  await expect(dato("Venta usada")).toHaveText(pesos(40_000_000).replace(" ", "\u00a0"));
  const tabla = zona.getByRole("table");
  const usada = tabla.getByRole("cell", { name: /Usada/ });
  await expect(usada).toHaveCount(1);
  await expect(usada).toContainText("279.000");
  await expect(tabla.getByRole("row", { name: /^Traspaso/ })).toContainText("Usada");
  await zona.getByRole("button", { name: "Ver desglose" }).click();
  await expect(zona.getByText("Derechos del organismo")).toBeVisible();
  await zona.getByRole("button", { name: /Ver cobros/ }).click();
  await expect(zona.getByText("Estampilla de prueba")).toBeVisible();
  await expect(zona.getByText("Por confirmar si aplica")).toBeVisible();
  await capturar(p, info, "resultado", panel(p));
  // Fuera de Datos comerciales y sin campos para escribir totales.
  await expect(zona.getByRole("textbox")).toHaveCount(0);
  await expect(zona.getByRole("spinbutton")).toHaveCount(0);
});

test("HU15307 AC2 sin cobro de impuesto no hay aviso", async ({ paginaComo }) => {
  const t = crearTramite();
  try {
    await ponerOrganismo(211_000, "NO");
    const p = await paginaComo("gestor");
    await abrirResumen(p, t);
    expect((await cotizarEnPantalla(p)).recibido.taxOrSemaforizacionNotice).toBe(false);
    await expect(panel(p).getByText(/impuesto \/ semaforización/)).toHaveCount(0);
  } finally {
    await ponerOrganismo();
  }
});

test("HU15307 los comparendos se advierten sin bloquear más la radicación", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const estado = async () => {
    const { json } = await llamar("gestor", "GET", `/api/v1/tramites/instances/${t.id}/wizard`);
    return [json.canSubmit, json.blockers, json.steps.map((s: { key: string; status: string }) => [s.key, s.status])];
  };
  const antes = await estado();
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const pie = p.getByRole("button", { name: /enviar|radicar/i });
  const botones = async () => Promise.all((await pie.all()).map(async (b) => [await b.textContent(), await b.isEnabled()]));
  await cotizarEnPantalla(p);
  const sin = await botones();
  expect(sin.length).toBeGreaterThan(0);
  ponerPersona(t.comprador, [{ numero: "C-1", valor: 90_000 }]);
  expect((await cotizarEnPantalla(p)).recibido.hasFines).toBe(true);
  await expect(panel(p).getByText("Hay comparendos pendientes. El trámite no procede hasta pagarlos.")).toBeVisible();
  expect(await botones()).toEqual(sin);
  expect(await estado()).toEqual(antes);
  await capturar(p, info, "comparendos", panel(p));
});

test("HU15307 error de lectura: ofrece Reintentar, que solo lee", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const p = await paginaComo("gestor");
  // Único corte simulado: el servidor real no falla a pedido.
  await p.route(/\/quote$/, (r) => r.fulfill({ status: 500, json: {} }));
  await abrirResumen(p, t);
  await expect(panel(p).getByText("No pudimos cargar la cotización.")).toBeVisible();
  await expect(panel(p).getByRole("button", { name: "Cotizar" })).toHaveCount(0);
  await capturar(p, info, "error", panel(p));
  await p.unroute(/\/quote$/);
  await panel(p).getByRole("button", { name: "Reintentar" }).click();
  await expect(panel(p).getByText("Este trámite todavía no tiene cotización.")).toBeVisible();
});

test("HU15307 salir y volver durante la espera no envía otra petición y muestra el resultado", async ({ paginaComo }) => {
  const t = crearTramite({ vehiculo: { demoraRuntMs: 6000 } });
  const p = await paginaComo("gestor");
  const enviadas: string[] = [];
  p.on("request", (r) => r.method() === "POST" && r.url().endsWith("/quote") && enviadas.push(r.url()));
  await abrirResumen(p, t);
  await panel(p).getByRole("button", { name: "Cotizar" }).click();
  await p.getByRole("button", { name: /^Paso \d+: Requisitos/ }).click();
  await expect(panel(p)).toHaveCount(0);
  await p.getByRole("button", { name: /^Paso \d+: Resumen/ }).click();
  await expect(panel(p).getByText(/Consultando RUNT/)).toBeVisible();
  await expect(panel(p).getByText(pesos(MONTOS.organismo + 400_000 + MONTOS.servicio + MONTOS.soat), { exact: true })).toBeVisible();
  expect(enviadas).toHaveLength(1);
});
