import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { llamadas, ponerPersona } from "./escenarios";
import { capturar } from "./ui";
import {
  abrirResumen, cotizarEnPantalla, crearTramite, datosAjenos, MONTOS, panel, pesos, rubro, rutaCotizacion, sembrarTarifas, sumar, type TramitePrueba,
} from "./tramites";

test.beforeAll(sembrarTarifas);

const cotizar = (t: TramitePrueba, currentQuoteId: string | null = null) => llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId });
const guardadas = (id: string) => Number(sql(`SELECT count(*) FROM tramites.procedure_instance_quotes WHERE procedure_instance_id = ${lit(id)}`)[0][0]);

test("HU15304 AC1 cotiza un traspaso, el total es la suma de los rubros y sigue igual al recargar", async ({ paginaComo }, info) => {
  // El comparendo A-1 sale por la placa y por el comprador: se cobra una vez.
  const t = crearTramite({ vehiculo: { multas: [{ numero: "A-1", valor: 500_000 }] } });
  ponerPersona(t.comprador, [{ numero: "a 1", valor: 500_000 }, { numero: "B-2", valor: 120_000 }]);
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  await expect(panel(p).getByText("Este trámite todavía no tiene cotización.")).toBeVisible();
  await capturar(p, info, "vacio", panel(p));
  sql(`UPDATE tramites.procedure_instances SET consolidado_wizard_vigente = true, consolidado_maestro_vigente = true WHERE id = ${lit(t.id)}`);
  const antes = datosAjenos(t.id);
  const r = await cotizarEnPantalla(p);
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(r.enviado).toEqual({ currentQuoteId: null });

  // Venta 40.000.000 > avalúo 38.000.000: la retención es el 1 % de la venta.
  const retencion = 400_000;
  const comparendos = 620_000;
  const total = MONTOS.organismo + retencion + MONTOS.servicio + MONTOS.soat + comparendos;
  expect(total).toBe(1_909_000);
  expect(r.recibido.lines.map((l: { concept: string; amountCop: number }) => [l.concept, l.amountCop])).toEqual([
    ["organism", MONTOS.organismo], ["retention", retencion], ["flit_service", MONTOS.servicio], ["soat", MONTOS.soat], ["fines", comparendos],
  ]);
  expect(r.recibido.totalCop).toBe(total);
  expect(sumar(r.recibido)).toBe(total);

  const comprobar = async () => {
    const zona = panel(p);
    await expect(zona.getByText(pesos(total), { exact: true })).toBeVisible();
    for (const monto of [MONTOS.organismo, retencion, MONTOS.servicio, MONTOS.soat, comparendos])
      await expect(zona.getByText(pesos(monto), { exact: true }).first()).toBeVisible();
    await expect(zona.getByText("Fuente: Tarifario del organismo")).toBeVisible();
    await expect(zona.getByText("Estimación hasta conciliar.")).toBeVisible();
    await expect(zona.getByText(/Este organismo cobra impuesto \/ semaforización/)).toBeVisible();
    await expect(zona.getByText("Hay comparendos pendientes. El trámite no procede hasta pagarlos.")).toBeVisible();
    await expect(zona.getByText("Vehículo: 1 comparendo por $ 500.000")).toBeVisible();
    await expect(zona.getByText("Comprador: 2 comparendos por $ 620.000")).toBeVisible();
    await expect(zona.getByText("Vendedor: sin comparendos")).toBeVisible();
  };
  await comprobar();
  expect(datosAjenos(t.id)).toEqual(antes);
  await capturar(p, info, "cotizado", panel(p));
  await p.reload();
  await comprobar();
  const leida = await llamar("gestor", "GET", rutaCotizacion(t.id));
  expect(leida.json).toEqual(r.recibido);
  expect(leida.cabeceras.get("cache-control")).toContain("no-store");

  // Una vigente con sus cinco rubros; nada del trámite cambia y ningún documento de persona queda guardado.
  expect(sql(`SELECT q.is_current, q.total_cop, (SELECT count(*) FROM tramites.procedure_instance_quote_lines WHERE quote_id = q.id),
      (SELECT count(*) FROM tramites.procedure_instance_quote_fines WHERE quote_id = q.id), (SELECT count(document_number) FROM tramites.procedure_instance_quote_fines WHERE quote_id = q.id)
    FROM tramites.procedure_instance_quotes q WHERE procedure_instance_id = ${lit(t.id)}`)).toEqual([["t", String(total), "5", "2", "0"]]);
  for (const dato of [t.placa, t.comprador, t.vendedor]) expect(leida.texto).not.toContain(dato);
});

test("HU15304 AC2 sin vehículo en el RUNT no se guarda nada y la venta sigue igual", async ({ paginaComo }, info) => {
  const casos = [
    { vehiculo: { runt: "no_existe" as const }, espera: "422 vehiculo_no_encontrado", texto: "El vehículo no aparece en el RUNT. No se puede cotizar." },
    { vehiculo: { runt: "caido" as const }, espera: "503 runt_no_disponible", texto: "El RUNT no respondió. Intenta de nuevo en unos minutos." },
  ];
  for (const { vehiculo, espera, texto } of casos) {
    const t = crearTramite({ vehiculo });
    const p = await paginaComo("gestor");
    await abrirResumen(p, t);
    const antes = datosAjenos(t.id);
    const r = await cotizarEnPantalla(p);
    expect(`${r.status} ${r.recibido.error}`).toBe(espera);
    await expect(panel(p).getByText(texto)).toBeVisible();
    await capturar(p, info, espera, panel(p));
    expect(guardadas(t.id)).toBe(0);
    expect((await llamar("gestor", "GET", rutaCotizacion(t.id))).json.error).toBe("cotizacion_no_encontrada");
    expect(datosAjenos(t.id)).toEqual(antes);
  }
});

test("HU15304 el SOAT solo se cobra si el RUNT dice que está vencido", async () => {
  const caso = async (soat?: "vencido" | "vigente" | "sin_estado") => {
    const r = await cotizar(crearTramite({ vehiculo: { soat } }));
    expect(r.status, r.texto).toBe(200);
    const { status, amountCop, reasonCode } = rubro(r.json, "soat");
    return [status, amountCop, reasonCode];
  };
  expect(await caso("vencido")).toEqual(["calculated", MONTOS.soat, null]);
  expect(await caso("vigente")).toEqual(["not_applicable", null, "soat_vigente"]);
  expect(await caso("sin_estado")).toEqual(["unavailable", null, "soat_sin_vigencia"]);
  expect(await caso(undefined)).toEqual(["unavailable", null, "soat_sin_vigencia"]);
});

test("HU15304 un comparendo sin valor no tumba el guardado y no se suma en cero", async ({ paginaComo }, info) => {
  const t = crearTramite({ vehiculo: { multas: [{ numero: "A-1", valor: 500_000 }, { numero: "SIN-VALOR" }] } });
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const r = await cotizarEnPantalla(p);
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(rubro(r.recibido, "fines")).toMatchObject({ status: "unavailable", amountCop: null, reasonCode: "comparendo_sin_valor" });
  expect(r.recibido.totalCop).toBe(MONTOS.organismo + 400_000 + MONTOS.servicio + MONTOS.soat);
  expect(sql(`SELECT f.fine_number, f.amount_cop FROM tramites.procedure_instance_quote_fines f JOIN tramites.procedure_instance_quotes q ON q.id = f.quote_id
    WHERE q.procedure_instance_id = ${lit(t.id)} ORDER BY 1`)).toEqual([["A1", "500000"], ["SINVALOR", ""]]);
  await expect(panel(p).getByText("Hay comparendos sin valor informado.")).toBeVisible();
  await expect(panel(p).getByText("Estos comparendos no se sumaron al total.")).toBeVisible();
  await expect(panel(p).getByText("No incluye: Comparendos. Falta el valor de ese rubro.")).toBeVisible();
  await panel(p).getByRole("button", { name: "Ver números de comparendo" }).click();
  await expect(panel(p).getByText("SINVALOR · Valor sin informar")).toBeVisible();
  await capturar(p, info, "sin-valor", panel(p));
});

test("HU15304 un proveedor caído deja su rubro No disponible, nunca en cero", async ({ paginaComo }, info) => {
  const t = crearTramite({ vehiculo: { multas: "caido", fasecolda: "caido" } });
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  const r = await cotizarEnPantalla(p);
  expect(r.status, JSON.stringify(r.recibido)).toBe(200);
  expect(rubro(r.recibido, "retention")).toMatchObject({ status: "unavailable", amountCop: null, reasonCode: "avaluo_no_disponible" });
  expect(rubro(r.recibido, "fines")).toMatchObject({ status: "unavailable", amountCop: null, reasonCode: "comparendos_consulta_fallida" });
  expect(r.recibido.totalCop).toBe(MONTOS.organismo + MONTOS.servicio + MONTOS.soat);
  await expect(panel(p).getByText("No disponible")).toHaveCount(2);
  await expect(panel(p).getByText("Vehículo: no se pudo consultar")).toBeVisible();
  await expect(panel(p).getByText(/^\$\s0$/)).toHaveCount(0);
  await capturar(p, info, "proveedores-caidos", panel(p));

  const sinLista = await cotizar(crearTramite({ vehiculo: { multas: "sin_lista" } }));
  expect(rubro(sinLista.json, "fines")).toMatchObject({ status: "unavailable", amountCop: null });
  expect(sinLista.json.hasFines).toBe(true);
});

test("HU15304 la retención usa el mayor entre venta y avalúo y solo aplica a vendedor natural", async () => {
  const retencion = async (o: Parameters<typeof crearTramite>[0]) => {
    const r = await cotizar(crearTramite(o));
    expect(r.status, r.texto).toBe(200);
    const { status, amountCop, reasonCode } = rubro(r.json, "retention");
    return [status, amountCop, reasonCode, r.json.saleBelowAppraisal];
  };
  expect(await retencion({ venta: 30_000_000 })).toEqual(["calculated", 380_000, null, true]);
  expect(await retencion({ venta: 38_000_000 })).toEqual(["calculated", 380_000, null, false]);
  expect(await retencion({ vendedorNit: true })).toEqual(["not_applicable", null, "vendedor_juridico", false]);
  expect(await retencion({ venta: null })).toEqual(["unavailable", null, "venta_no_registrada", false]);
});

test("HU15304 una consulta de prueba se avisa en el rubro", async () => {
  const r = await cotizar(crearTramite({ vehiculo: { simulado: true } }));
  expect(r.status, r.texto).toBe(200);
  expect(rubro(r.json, "organism").warning).toBe("Consulta de prueba.");
});

test("HU15304 los proveedores reciben la placa sin documento y cada persona una sola vez", async () => {
  const t = crearTramite();
  expect((await cotizar(t)).status).toBe(200);
  expect(llamadas(t.placa).map((l) => l.metodo).sort()).toEqual(["ConsultarAvaluos", "ConsultarMultas", "ConsultarVehiculo"]);
  for (const doc of [t.comprador, t.vendedor]) expect(llamadas(doc)).toMatchObject([{ metodo: "ConsultarMultas", placa: "" }]);
});
