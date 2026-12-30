import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { llamadas, ponerVehiculo } from "./escenarios";
import { OT } from "./entorno";
import { capturar, escrituras } from "./ui";
import {
  abrirDetalle, abrirResumen, cotizarEnPantalla, crearTramite, datosAjenos, MONTOS, panel, pesos, ponerEstado, ponerOrganismo, ponerServicio, ponerSoat,
  rutaCotizacion, sembrarTarifas, sumar, tarjeta,
} from "./tramites";

test.beforeAll(sembrarTarifas);

const posts = (vistas: string[]) => vistas.filter((v) => v.endsWith("/quote"));
const consultasRunt = (placa: string) => llamadas(placa).filter((l) => l.metodo === "ConsultarVehiculo").length;

test("HU15305 AC1 recotiza con la venta y las tarifas nuevas; lo ya cotizado en otro trámite no cambia", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const otro = crearTramite();
  const congelada = (await llamar("gestor", "POST", rutaCotizacion(otro.id), { currentQuoteId: null })).json;
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const primera = (await cotizarEnPantalla(p)).recibido;
  expect(primera.totalCop).toBe(MONTOS.organismo + 400_000 + MONTOS.servicio + MONTOS.soat);
  try {
    await ponerOrganismo(310_000);
    await ponerSoat(500_000);
    await ponerServicio(t.empresa, "TRASPASO_STANDARD", 175_000);
    const venta = await llamar("gestor", "PUT", `/api/v1/tramites/instances/${t.id}/commercial`, { valorVenta: 55_000_000, causal: "COMPRAVENTA" });
    expect(venta.status, venta.texto).toBeLessThan(300);
    // Cambiar tarifas o venta no toca lo guardado.
    expect((await llamar("gestor", "GET", rutaCotizacion(t.id))).json).toEqual(primera);

    await abrirResumen(p, t);
    const antes = datosAjenos(t.id);
    const r = await cotizarEnPantalla(p);
    expect(r.status, JSON.stringify(r.recibido)).toBe(200);
    expect(r.enviado).toEqual({ currentQuoteId: primera.id });
    const total = 310_000 + 69_000 + 550_000 + 175_000 + 500_000;
    expect([r.recibido.totalCop, sumar(r.recibido), r.recibido.saleCop]).toEqual([total, total, 55_000_000]);
    await expect(panel(p).getByText(pesos(total), { exact: true })).toBeVisible();
    await expect(panel(p).getByText("Cotización actualizada.")).toBeVisible();
    await capturar(p, info, "recotizado", panel(p));
    expect(datosAjenos(t.id)).toEqual(antes);
    expect(sql(`SELECT is_current, total_cop FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = ${lit(t.id)} ORDER BY quoted_at`))
      .toEqual([["f", String(primera.totalCop)], ["t", String(total)]]);
    expect(consultasRunt(t.placa)).toBe(2);
    expect((await llamar("gestor", "GET", rutaCotizacion(otro.id))).json).toEqual(congelada);
  } finally {
    await ponerOrganismo();
    await ponerSoat(MONTOS.soat);
    await ponerServicio(t.empresa, "TRASPASO_STANDARD", MONTOS.servicio);
  }
});

test("HU15305 abrir Resumen y detalle no cotiza; un clic o un doble clic envían un solo POST", async ({ paginaComo }) => {
  const t = crearTramite({ vehiculo: { demoraRuntMs: 1500 } });
  const p = await paginaComo("gestor");
  const tramites = "/api/v1/tramites/";
  expect(posts(await escrituras(p, () => abrirResumen(p, t), tramites))).toEqual([]);
  expect(posts(await escrituras(p, () => abrirDetalle(p, t), tramites))).toEqual([]);
  await expect(tarjeta(p).getByText("Este trámite todavía no tiene cotización.")).toBeVisible();
  expect(consultasRunt(t.placa)).toBe(0);
  const boton = () => tarjeta(p).getByRole("button", { name: /^(Cotizar|Recotizar|Cotizando…)$/ });
  const listo = () => expect(tarjeta(p).getByText("Cotización actualizada.")).toBeVisible();
  expect(posts(await escrituras(p, async () => { await boton().click(); await listo(); }, tramites))).toHaveLength(1);
  expect(posts(await escrituras(p, async () => {
    await boton().dblclick();
    await expect(tarjeta(p).getByText(/Consultando RUNT/)).toBeVisible();
    await listo();
  }, tramites))).toHaveLength(1);
  expect(consultasRunt(t.placa)).toBe(2);
});

test("HU15305 dos sesiones: la segunda recibe 409 y ve la vigente; dos POST a la vez dejan una sola", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  await cotizarEnPantalla(p);
  const vigente = (await llamar("superA", "GET", rutaCotizacion(t.id), undefined, t.empresa)).json;
  const ajena = await llamar("superA", "POST", rutaCotizacion(t.id), { currentQuoteId: vigente.id }, t.empresa);
  expect(ajena.status, ajena.texto).toBe(200);
  const r = await cotizarEnPantalla(p);
  expect(`${r.status} ${r.recibido.error}`).toBe("409 conflicto_concurrencia");
  await expect(panel(p).getByRole("alert")).toBeVisible();
  await capturar(p, info, "conflicto", panel(p));
  // Tras el conflicto la pantalla ya conoce la vigente y puede cotizar de nuevo.
  const otra = await cotizarEnPantalla(p);
  expect([otra.status, otra.enviado.currentQuoteId]).toEqual([200, ajena.json.id]);

  ponerVehiculo(t.placa, { clase: "AUTOMOVIL", organismo: OT.nombre, cilindraje: 1300, soat: "vigente", fasecolda: 38_000_000, demoraRuntMs: 1500 });
  const dos = await Promise.all([1, 2].map(() => llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: otra.recibido.id })));
  expect(dos.map((x) => `${x.status} ${x.json.error ?? ""}`).sort()).toEqual(["200 ", "409 cotizacion_en_curso"]);
  expect(sql(`SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = ${lit(t.id)} AND is_current`)).toEqual([["1"]]);
});

test("HU15305 si el RUNT cae al recotizar, se conserva la anterior", async ({ paginaComo }, info) => {
  const t = crearTramite();
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const primera = (await cotizarEnPantalla(p)).recibido;
  ponerVehiculo(t.placa, { runt: "caido" });
  expect((await cotizarEnPantalla(p)).status).toBe(503);
  await expect(panel(p).getByText("El RUNT no respondió. Intenta de nuevo en unos minutos. Se conserva la cotización anterior.")).toBeVisible();
  await expect(panel(p).getByText(pesos(primera.totalCop), { exact: true })).toBeVisible();
  await capturar(p, info, "conserva", panel(p));
  expect((await llamar("gestor", "GET", rutaCotizacion(t.id))).json).toEqual(primera);
});

test("HU15305 AC2 fuera de borrador el POST da 409 y no consulta proveedores", async () => {
  for (const estado of ["preparado", "preasignacion", "asignado", "entregado", "aprobado", "rechazado", "anulado", "revocado"]) {
    const t = crearTramite();
    const primera = (await llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: null })).json;
    ponerEstado(t.id, estado);
    const r = await llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: primera.id });
    expect(`${estado} ${r.status} ${r.json.error}`).toBe(`${estado} 409 cotizacion_solo_borrador`);
    expect(consultasRunt(t.placa), estado).toBe(1);
  }
});

test("HU15305 una consulta de más de 30 s pasa por el gateway sin cortarse", async ({ paginaComo }, info) => {
  const t = crearTramite({ vehiculo: { demoraRuntMs: 22_000, demoraMultasMs: 14_000 } });
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const espera = p.waitForResponse((r) => r.request().method() === "POST" && r.url().endsWith("/quote"), { timeout: 70_000 });
  const inicio = Date.now();
  await panel(p).getByRole("button", { name: "Cotizar" }).click();
  await expect(panel(p).getByText("Sigue en proceso. No cierres esta ventana.")).toBeVisible({ timeout: 30_000 });
  await capturar(p, info, "espera-larga", panel(p));
  const r = await espera;
  const segundos = (Date.now() - inicio) / 1000;
  info.annotations.push({ type: "segundos", description: segundos.toFixed(1) });
  expect(r.status()).toBe(200);
  expect(segundos).toBeGreaterThan(35);
  await expect(panel(p).getByText("Cotización actualizada.")).toBeVisible();
  await capturar(p, info, "lista", panel(p));
});
