import { randomUUID } from "node:crypto";
import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { OTRA_EMPRESA } from "./entorno";
import { llamadas, ponerPersona, ponerVehiculo } from "./escenarios";
import { ponerCaso, simular } from "./simulador";
import { COLOR_ORGANISMO, crearTramite, empresaPropia, MONTOS, ponerServicio, rubro, rutaCotizacion, sembrarTarifas, sumar, tipo } from "./tramites";

test.beforeAll(sembrarTarifas);

const conteos = () => sql(`SELECT (SELECT count(*) FROM tramites.procedure_instances), (SELECT count(*) FROM tramites.procedure_instance_quotes),
  (SELECT count(*) FROM tramites.procedure_instance_quote_lines), (SELECT count(*) FROM tramites.procedure_instance_quote_fines),
  (SELECT count(*) FROM tramites.procedure_instance_commercial), (SELECT count(*) FROM tramites.procedure_instance_actors)`)[0];
const rastros = () => Number(sql("SELECT count(*) FROM admin.tenant_config_audit_logs WHERE entity_name = 'quote_simulation'")[0][0]);
const cc = (number: string) => ({ type: "CC", number });
const traspaso = (o: Record<string, unknown>) => ({ procedureTypeId: tipo("TRASPASO_STANDARD"), companyTenantId: empresaPropia(), ...o });
const ver = (q: Parameters<typeof rubro>[0], concepto: string) => {
  const { status, amountCop, reasonCode } = rubro(q, concepto);
  return [status, amountCop, reasonCode];
};

test("HU15310 AC1 simular da lo mismo que cotizar un trámite equivalente y no guarda ninguno de los dos", async () => {
  const multas = { vehiculo: [{ numero: "A-1", valor: 500_000 }, { valor: 80_000 }], comprador: [{ numero: "A 1", valor: 500_000 }, { valor: 80_000 }] };
  const t = crearTramite({ venta: 30_000_000, vehiculo: { multas: multas.vehiculo } });
  ponerPersona(t.comprador, multas.comprador);
  const cotizado = await llamar("gestor", "POST", rutaCotizacion(t.id), { currentQuoteId: null });
  expect(cotizado.status, cotizado.texto).toBe(200);

  const antes = conteos();
  const r = await simular(traspaso({ plate: ` ${t.placa.slice(0, 3)}-${t.placa.slice(3)} `.toLowerCase(), saleCop: 30_000_000, sellerIsNaturalPerson: true, buyerDocument: cc(t.comprador), sellerDocument: cc(t.vendedor) }));
  expect(r.status, r.texto).toBe(200);
  // El comparendo con número se suma una vez; los que no lo traen se suman todos.
  const total = MONTOS.organismo + 380_000 + MONTOS.servicio + MONTOS.soat + 660_000;
  expect([r.json.totalCop, sumar(r.json), cotizado.json.totalCop]).toEqual([total, total, total]);
  const { simulatedAt, procedureType, company, ...simulada } = r.json;
  // La simulación no devuelve la lista de comparendos ni lo propio de un trámite.
  const { id, procedureInstanceId, quotedAt, frozenAt, canRequote, reconciliation, fines, ...guardada } = cotizado.json;
  expect([id, procedureInstanceId, quotedAt, canRequote].every(Boolean) && !frozenAt && !reconciliation && fines.length === 3).toBe(true);
  expect(simulada).toEqual(guardada);
  expect([procedureType.id, company.id, Math.abs(Date.parse(simulatedAt) - Date.now()) < 60_000]).toEqual([tipo("TRASPASO_STANDARD"), t.empresa, true]);
  expect(r.cabeceras.get("cache-control")).toContain("no-store");

  expect(conteos(), "no crea trámite ni cotización").toEqual(antes);
  expect((await llamar("gestor", "GET", rutaCotizacion(t.id))).json, "la del trámite sigue igual").toEqual(cotizado.json);
  for (const dato of [t.placa, t.comprador, t.vendedor, t.radicado]) expect(r.texto).not.toContain(dato);
});

test("HU15310 AC1 queda un rastro con quién y para qué gestora, sin placa ni documentos", async () => {
  const c = ponerCaso();
  const antes = rastros();
  expect((await simular(traspaso({ plate: c.placa, companyTenantId: OTRA_EMPRESA, buyerDocument: cc(c.comprador) }))).status).toBe(200);
  expect(rastros() - antes).toBe(1);
  const [[fila, operacion, resultado, autor, empresa, valor]] = sql(`SELECT to_jsonb(a)::text, operation, result, u.email, tenant_id, new_value FROM admin.tenant_config_audit_logs a
    JOIN identity.users u ON u.id = a.changed_by WHERE entity_name = 'quote_simulation' ORDER BY changed_at DESC LIMIT 1`);
  expect([operacion, resultado, autor, empresa]).toEqual(["simulate", "success", "e2e.super.a@flit.local", OTRA_EMPRESA]);
  expect(JSON.parse(valor)).toMatchObject({ procedureTypeId: tipo("TRASPASO_STANDARD"), buyerDocument: true, sellerDocument: false });
  for (const dato of [c.placa, c.comprador, c.vendedor]) expect(fila).not.toContain(dato);
  // Tampoco en la otra auditoría, que copia filas completas.
  for (const dato of [c.placa, c.comprador]) expect(sql(`SELECT count(*) FROM audit.audit_logs WHERE new_data::text LIKE '%' || ${lit(dato)} || '%'`)).toEqual([["0"]]);
});

test("HU15310 AC2 sin placa, con VIN o con datos que no cuadran no consulta a nadie", async () => {
  const c = ponerCaso();
  const VIN = "9FKPRUEBA00000001";
  const base = traspaso({ plate: c.placa });
  const casos: [string, Record<string, unknown>, string][] = [
    ["sin placa", { ...base, plate: null }, "422 simulacion_requiere_placa"],
    ["placa en blanco", { ...base, plate: "  " }, "422 simulacion_requiere_placa"],
    ["matrícula sin placa", { ...base, plate: undefined, procedureTypeId: tipo("MATRICULA_NUEVA") }, "422 simulacion_requiere_placa"],
    ["VIN en la placa", { ...base, plate: VIN }, "422 simulacion_requiere_placa"],
    ["placa y VIN", { ...base, vin: VIN }, "422 simulacion_requiere_placa"],
    ["placa mal escrita", { ...base, plate: "AB#1" }, "422 placa_invalida"],
    ["tipo inventado", { ...base, procedureTypeId: randomUUID() }, "422 tipo_no_encontrado"],
    ["gestora inventada", { ...base, companyTenantId: randomUUID() }, "422 compania_no_encontrada"],
    ["documento mal escrito", { ...base, buyerDocument: cc("1.234") }, "422 documento_invalido"],
    ["NIT con dígito de verificación", { ...base, buyerDocument: { type: "NIT", number: "9001234561" } }, "422 documento_invalido"],
    ["vendedor fuera de Traspaso", { ...base, procedureTypeId: tipo("CAMBIO_COLOR"), sellerIsNaturalPerson: true }, "422 vendedor_no_aplica"],
    ["vendedor que se contradice", { ...base, sellerIsNaturalPerson: false, sellerDocument: cc(c.vendedor) }, "422 vendedor_inconsistente"],
    ["venta negativa", { ...base, saleCop: -1 }, "422 monto_invalido"],
    ["venta sobre el máximo", { ...base, saleCop: 1_000_000_000_000 }, "422 monto_invalido"],
  ];
  const antes = [rastros(), ...conteos()];
  for (const [caso, cuerpo, espera] of casos) {
    const r = await simular(cuerpo);
    expect.soft(`${r.status} ${r.json?.error}`, caso).toBe(espera);
    for (const dato of [c.placa, VIN, c.vendedor]) expect.soft(r.texto, `${caso}: el error no repite lo escrito`).not.toContain(dato);
  }
  expect(llamadas(c.placa)).toEqual([]);
  expect([rastros(), ...conteos()]).toEqual(antes);
});

test("HU15310 AC2 lo que no se sabe queda No disponible y no suma", async () => {
  const c = ponerCaso();
  // Solo la placa: sin venta, vendedor ni documentos.
  let r = await simular(traspaso({ plate: c.placa }));
  expect(r.status, r.texto).toBe(200);
  expect(ver(r.json, "retention")).toEqual(["unavailable", null, "vendedor_no_informado"]);
  expect(ver(r.json, "fines")).toEqual(["unavailable", null, "documento_no_informado"]);
  expect(r.json.finesSources.map((f: { status: string }) => f.status).sort()).toEqual(["answered", "not_requested", "not_requested"]);
  expect(r.json.totalCop).toBe(MONTOS.organismo + MONTOS.servicio + MONTOS.soat);
  expect(llamadas(c.placa).map((l) => l.metodo).sort(), "sin vendedor ni venta no se paga el avalúo").toEqual(["ConsultarMultas", "ConsultarVehiculo"]);

  const sinOrganismo = ponerCaso({ organismo: undefined, fasecolda: undefined });
  r = await simular(traspaso({ plate: sinOrganismo.placa, saleCop: 40_000_000, sellerIsNaturalPerson: true }));
  expect(ver(r.json, "organism")).toEqual(["unavailable", null, "organismo_no_identificado"]);
  expect(ver(r.json, "retention")).toEqual(["unavailable", null, "avaluo_no_disponible"]);
  expect(r.json.totalCop).toBe(MONTOS.servicio + MONTOS.soat);

  r = await simular(traspaso({ plate: ponerCaso().placa, saleCop: 40_000_000, sellerIsNaturalPerson: false }));
  expect(ver(r.json, "retention")).toEqual(["not_applicable", null, "vendedor_juridico"]);
});

test("HU15310 el vehículo que no aparece y el RUNT caído se distinguen", async () => {
  const c = ponerCaso({ runt: "no_existe" });
  let r = await simular(traspaso({ plate: c.placa }));
  expect(`${r.status} ${r.json.error}`).toBe("422 vehiculo_no_encontrado");
  ponerVehiculo(c.placa, { runt: "caido" });
  r = await simular(traspaso({ plate: c.placa }));
  expect(`${r.status} ${r.json.error}`).toBe("503 runt_no_disponible");
});

test("HU15310 un trámite de Otros y una matrícula con placa: sin retención y con el organismo del RUNT", async () => {
  await ponerServicio(empresaPropia(), "CAMBIO_COLOR", 90_000);
  const c = ponerCaso({ multas: [{ numero: "C-1", valor: 100_000 }] });
  const color = await simular({ plate: c.placa, procedureTypeId: tipo("CAMBIO_COLOR"), companyTenantId: empresaPropia(), buyerDocument: cc(c.comprador) });
  expect(color.status, color.texto).toBe(200);
  expect(ver(color.json, "retention")).toEqual(["not_applicable", null, "no_es_traspaso"]);
  expect(color.json.totalCop).toBe(COLOR_ORGANISMO + 90_000 + MONTOS.soat + 100_000);
  const matricula = await simular({ plate: c.placa, procedureTypeId: tipo("MATRICULA_NUEVA"), companyTenantId: empresaPropia() });
  expect(matricula.status, matricula.texto).toBe(200);
  expect(matricula.json.transitOffice).not.toBeNull();
  expect(ver(matricula.json, "organism")).toEqual(["unavailable", null, "tarifa_organismo_no_encontrada"]);
});

test("HU15310 permisos por el gateway: 401 sin sesión, 403 a quien no es Super Admin y X-Tenant-Id no cambia nada", async () => {
  const c = ponerCaso();
  const cuerpo = traspaso({ plate: c.placa });
  const antes = rastros();
  expect((await simular(cuerpo, null)).status).toBe(401);
  for (const rol of ["gestor", "consulta", "ajeno", "sinPermiso"] as const) {
    expect.soft((await simular(cuerpo, rol)).status, rol).toBe(403);
    expect.soft((await simular({}, rol, OTRA_EMPRESA)).status, `${rol}, cuerpo vacío`).toBe(403);
  }
  expect(llamadas(c.placa)).toEqual([]);
  expect(rastros()).toBe(antes);
  const r = await simular(cuerpo, "superA", OTRA_EMPRESA);
  expect([r.status, r.json.company.id]).toEqual([200, empresaPropia()]);
});

test("HU15310 dos simulaciones a la vez de la misma placa: una sola consulta", async () => {
  const c = ponerCaso({ demoraRuntMs: 1500 });
  const r = await Promise.all([1, 2].map(() => simular(traspaso({ plate: c.placa }), "superB")));
  expect(r.map((x) => `${x.status} ${x.json.error ?? ""}`.trim()).sort()).toEqual(["200", "409 cotizacion_en_curso"]);
  expect(llamadas(c.placa).filter((l) => l.metodo === "ConsultarVehiculo")).toHaveLength(1);
});
