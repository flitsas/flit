import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { OTRA_EMPRESA } from "./entorno";
import { conciliar, crearAprobado, crearTramite, datosAjenos, MONTOS, ponerEstado, rutaConciliacion, rutaCotizacion, sembrarTarifas } from "./tramites";

test.beforeAll(sembrarTarifas);

const guardadas = (id: string) => Number(sql(`SELECT count(*) FROM tramites.procedure_instance_quote_reconciliations WHERE procedure_instance_id = ${lit(id)}`)[0][0]);
const texto = (r: { status: number; json: { error?: string } }) => `${r.status} ${r.json?.error ?? ""}`.trim();

test("HU15312 AC1 registra la factura contra el rubro del organismo, guarda el historial y no toca la venta ni el total", async () => {
  const { t, cotizacion } = await crearAprobado();
  const antes = datosAjenos(t.id);
  const vacia = await llamar("superA", "GET", rutaConciliacion(t.id), undefined, t.empresa);
  expect([vacia.status, vacia.json.canReconcile, vacia.json.blockedReason, vacia.json.items, vacia.json.quote.organismAmountCop]).toEqual([200, true, null, [], MONTOS.organismo]);
  expect(vacia.cabeceras.get("cache-control")).toContain("no-store");

  const primera = await conciliar(t, cotizacion.id, 300_000);
  expect(primera.status, primera.texto).toBe(201);
  expect(primera.json.items).toMatchObject([
    { quoteId: cotizacion.id, invoiceAmountCop: 300_000, quotedOrganismAmountCop: MONTOS.organismo, differenceCop: 21_000, isCurrent: true, isComparable: true, reconciledByName: "E2E Super A" },
  ]);
  const segunda = await conciliar(t, cotizacion.id, 279_000, primera.json.items[0].id, "superB");
  expect(segunda.status, segunda.texto).toBe(201);
  expect(segunda.json.items.map((i: { invoiceAmountCop: number; differenceCop: number; isCurrent: boolean; reconciledByName: string }) => [i.invoiceAmountCop, i.differenceCop, i.isCurrent, i.reconciledByName]))
    .toEqual([[279_000, 0, true, "E2E Super B"], [300_000, 21_000, false, "E2E Super A"]]);

  expect(datosAjenos(t.id)).toEqual(antes);
  const leida = (await llamar("gestor", "GET", rutaCotizacion(t.id))).json;
  expect([leida.totalCop, leida.lines]).toEqual([cotizacion.totalCop, cotizacion.lines]);
  expect(leida.reconciliation).toMatchObject({ invoiceAmountCop: 279_000, differenceCop: 0, isComparable: true });
});

test("HU15312 AC2 solo en aprobado y con el valor del organismo; un valor fuera de rango o una versión vieja no se guardan", async () => {
  const borrador = crearTramite();
  const q = (await llamar("gestor", "POST", rutaCotizacion(borrador.id), { currentQuoteId: null })).json;
  for (const estado of ["borrador", "preparado"]) {
    ponerEstado(borrador.id, estado);
    expect(texto(await conciliar(borrador, q.id, 300_000)), estado).toBe("409 conciliacion_solo_aprobado");
  }
  const sinCotizar = crearTramite({ estado: "aprobado" });
  expect(texto(await conciliar(sinCotizar, q.id, 300_000))).toBe("422 cotizacion_ausente");
  const sinOrganismo = await crearAprobado({ vehiculo: { clase: "CLASE INVENTADA" } });
  expect(texto(await conciliar(sinOrganismo.t, sinOrganismo.cotizacion.id, 300_000))).toBe("422 organismo_no_disponible");

  const { t, cotizacion } = await crearAprobado();
  for (const monto of [0, -1, 1_000_000_000_000, null]) expect.soft(texto(await conciliar(t, cotizacion.id, monto)), String(monto)).toBe("422 monto_invalido");
  expect(texto(await conciliar(t, q.id, 300_000)), "otra cotización").toBe("409 conflicto_concurrencia");
  const una = await conciliar(t, cotizacion.id, 300_000);
  expect(una.status).toBe(201);
  expect(texto(await conciliar(t, cotizacion.id, 310_000)), "sin decir que ya había una").toBe("409 conflicto_concurrencia");
  expect([borrador.id, sinCotizar.id, sinOrganismo.t.id, t.id].map(guardadas)).toEqual([0, 0, 0, 1]);
});

test("HU15312 dos registros a la vez: entra uno", async () => {
  const { t, cotizacion } = await crearAprobado();
  const r = await Promise.all([conciliar(t, cotizacion.id, 300_000), conciliar(t, cotizacion.id, 310_000, null, "superB")]);
  expect(r.map(texto).sort()).toEqual(["201", "409 conflicto_concurrencia"]);
  expect(guardadas(t.id)).toBe(1);
});

test("HU15312 permisos por el gateway: 401, 403 y la empresa de X-Tenant-Id", async () => {
  const { t, cotizacion } = await crearAprobado({ empresa: OTRA_EMPRESA });
  const cuerpo = { quoteId: cotizacion.id, currentReconciliationId: null, invoiceAmountCop: 300_000 };
  const ambos = async (rol: Parameters<typeof llamar>[0], empresa?: string) =>
    [texto(await llamar(rol, "GET", rutaConciliacion(t.id), undefined, empresa)), texto(await llamar(rol, "POST", rutaConciliacion(t.id), cuerpo, empresa))].map((x) => x.replace(/^(401|403).*/, "$1"));
  expect(await ambos(null, t.empresa)).toEqual(["401", "401"]);
  for (const rol of ["ajeno", "gestor", "consulta", "sinPermiso"] as const) expect.soft(await ambos(rol, t.empresa), rol).toEqual(["403", "403"]);
  expect(await ambos("superA")).toEqual(["400 tenant_requerido", "400 tenant_requerido"]);
  expect(await ambos("superA", "0ad1c0de-0000-4000-8000-000000000003")).toEqual(["404 tramite_no_encontrado", "404 tramite_no_encontrado"]);
  expect(guardadas(t.id)).toBe(0);
  expect(await ambos("superA", t.empresa)).toEqual(["200", "201"]);
});

test("HU15312 AC2 si vuelve a borrador y se recotiza, el historial queda y deja de ser comparable hasta la siguiente", async () => {
  const { t, cotizacion } = await crearAprobado();
  const vieja = (await conciliar(t, cotizacion.id, 300_000)).json.items[0];
  ponerEstado(t.id, "borrador");
  const nueva = await llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: cotizacion.id });
  expect(nueva.status, nueva.texto).toBe(200);
  ponerEstado(t.id, "aprobado");
  const leida = (await llamar("superA", "GET", rutaConciliacion(t.id), undefined, t.empresa)).json;
  expect(leida.items).toMatchObject([{ id: vieja.id, invoiceAmountCop: 300_000, isCurrent: true, isComparable: false }]);
  const r = await conciliar(t, nueva.json.id, 290_000, vieja.id);
  expect(r.status, r.texto).toBe(201);
  expect(r.json.items.map((i: { isCurrent: boolean; isComparable: boolean }) => [i.isCurrent, i.isComparable])).toEqual([[true, true], [false, false]]);
});
