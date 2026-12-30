import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { OTRA_EMPRESA } from "./entorno";
import { llamadas } from "./escenarios";
import { capturar } from "./ui";
import { abrirDetalle, abrirResumen, crearTramite, pesos, ponerEstado, rutaCotizacion, sembrarTarifas, tarjeta, panel, type TramitePrueba } from "./tramites";

test.beforeAll(sembrarTarifas);

const nueva = { currentQuoteId: null };
async function cotizado(o?: Parameters<typeof crearTramite>[0]) {
  const t = crearTramite(o);
  const r = await llamar("superA", "POST", rutaCotizacion(t.id), nueva, t.empresa);
  expect(r.status, r.texto).toBe(200);
  return { t, cotizacion: r.json };
}

test("HU15306 AC1 al salir de borrador se congela y se ve lo guardado, sin botón", async ({ paginaComo }, info) => {
  const { t, cotizacion } = await cotizado();
  sql(`UPDATE tramites.procedure_instances SET consolidado_wizard_vigente = true, consolidado_maestro_vigente = true WHERE id = ${lit(t.id)}`);
  ponerEstado(t.id, "preparado");
  const leida = (await llamar("gestor", "GET", rutaCotizacion(t.id))).json;
  expect(leida.frozenAt).not.toBeNull();
  expect(leida.canRequote).toBe(false);
  expect({ ...leida, frozenAt: null, canRequote: true }).toEqual(cotizacion);
  expect(sql(`SELECT consolidado_wizard_vigente, consolidado_maestro_vigente FROM tramites.procedure_instances WHERE id = ${lit(t.id)}`)).toEqual([["t", "t"]]);

  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  await expect(tarjeta(p).getByText(pesos(cotizacion.totalCop), { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByRole("button", { name: /Cotizar|Recotizar/ })).toHaveCount(0);
  await capturar(p, info, "congelada", tarjeta(p));
});

test("HU15306 AC2 nunca cotizado: 404, sin cálculo al vuelo, y la tarjeta queda vacía", async ({ paginaComo }, info) => {
  const t = crearTramite({ estado: "preparado" });
  const r = await llamar("gestor", "GET", rutaCotizacion(t.id));
  expect(`${r.status} ${r.json.error}`).toBe("404 cotizacion_no_encontrada");
  const p = await paginaComo("gestor");
  await abrirDetalle(p, t);
  await expect(tarjeta(p).getByText("Este trámite no tiene cotización.")).toBeVisible();
  await expect(tarjeta(p).getByText(/Total estimado|\$/)).toHaveCount(0);
  await expect(tarjeta(p).getByRole("button", { name: /Cotizar/ })).toHaveCount(0);
  await capturar(p, info, "vacio", tarjeta(p));
  expect(llamadas(t.placa)).toEqual([]);
});

test("HU15306 accesos por la API: empresa ajena, Super Admin, solo consulta y sin sesión", async () => {
  const { t } = await cotizado();
  const ajeno: TramitePrueba = (await cotizado({ empresa: OTRA_EMPRESA })).t;
  const estado = async (...a: Parameters<typeof llamar>) => {
    const r = await llamar(...a);
    return `${r.status} ${r.json?.error ?? ""}`.trim();
  };
  // El orden es GET y POST en cada caso.
  const ambos = async (rol: Parameters<typeof llamar>[0], id: string, empresa?: string) =>
    [await estado(rol, "GET", rutaCotizacion(id), undefined, empresa), await estado(rol, "POST", rutaCotizacion(id), nueva, empresa)];
  const noEsta = "404 tramite_no_encontrado";
  expect(await ambos("ajeno", t.id)).toEqual([noEsta, noEsta]);
  expect(await ambos("ajeno", t.id, t.empresa), "la cabecera no abre otra empresa").toEqual([noEsta, noEsta]);
  expect(await ambos("superA", ajeno.id, OTRA_EMPRESA)).toEqual(["200", "409 conflicto_concurrencia"]);
  expect(await ambos("superA", ajeno.id, t.empresa)).toEqual([noEsta, noEsta]);
  // El POST no exige más que ver el trámite (riesgo aceptado en la revisión de seguridad): aquí solo se comprueba la lectura.
  expect(await estado("consulta", "GET", rutaCotizacion(t.id))).toBe("200");
  expect((await ambos(null, t.id)).map((x) => x.slice(0, 3))).toEqual(["401", "401"]);
  expect((await llamar("gestor", "GET", rutaCotizacion("no-es-un-id"))).status).toBe(404);
});

test("HU15306 Super Admin abre y recotiza el trámite de otra empresa", async ({ paginaComo }, info) => {
  const { t, cotizacion } = await cotizado({ empresa: OTRA_EMPRESA });
  const p = await paginaComo("superA");
  const empresas: (string | undefined)[] = [];
  p.on("request", (r) => r.url().endsWith("/quote") && empresas.push(r.headers()["x-tenant-id"]));
  await abrirResumen(p, t, true);
  await expect(panel(p).getByText(pesos(cotizacion.totalCop), { exact: true })).toBeVisible();
  await panel(p).getByRole("button", { name: "Recotizar" }).click();
  await expect(panel(p).getByText("Cotización actualizada.")).toBeVisible();
  await capturar(p, info, "super-admin", panel(p));
  await abrirDetalle(p, t);
  await expect(tarjeta(p).getByText(pesos(cotizacion.totalCop), { exact: true })).toBeVisible();
  expect(empresas.length).toBeGreaterThanOrEqual(3);
  expect(new Set(empresas)).toEqual(new Set([OTRA_EMPRESA]));
});

test("HU15306 quien solo consulta ve total y conceptos, sin botones de cotizar", async ({ paginaComo }, info) => {
  const { t, cotizacion } = await cotizado();
  const p = await paginaComo("consulta");
  const pedidas: string[] = [];
  p.on("request", (r) => r.url().includes("/api/v1/") && pedidas.push(`${r.method()} ${new URL(r.url()).pathname}`));
  await abrirDetalle(p, t);
  await expect(tarjeta(p).getByText(pesos(cotizacion.totalCop), { exact: true })).toBeVisible();
  await expect(tarjeta(p).getByRole("heading", { name: "Costo del trámite" })).toBeVisible();
  await expect(tarjeta(p).getByRole("button", { name: /Cotizar|Recotizar/ })).toHaveCount(0);
  await capturar(p, info, "solo-consulta", tarjeta(p));
  expect(pedidas.filter((r) => /POST .*\/quote|reconciliation|tariff/.test(r))).toEqual([]);
});
