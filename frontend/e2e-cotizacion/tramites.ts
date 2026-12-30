import { expect, type Page } from "playwright/test";
import { cargar, crearAnio, llamar } from "./api";
import { lit, sql } from "./db";
import { OT, OTRA_EMPRESA, type Rol } from "./entorno";
import { ponerPersona, ponerVehiculo, type Vehiculo } from "./escenarios";
import { excelLibro, type FilaExcel } from "./excel";
import { conPeticion } from "./ui";

/** El motor usa siempre las tarifas del año en curso en Colombia. */
export const ANIO_ACTUAL = Number(new Intl.DateTimeFormat("en", { timeZone: "America/Bogota", year: "numeric" }).format(new Date()));

/** Tarifas inventadas del año en curso, para un automóvil de 1300 cc. */
export const MONTOS = { organismo: 279_000, servicio: 150_000, soat: 460_000 };
export const COLOR_ORGANISMO = 115_000;

const filas = (organismo: number): FilaExcel[] => [
  { codigo: "TRASPASO", tipo: "TRASPASO_STANDARD", organismo, runt: 69_000 },
  { codigo: "TRASPASO", clase: "MOTO", tipo: "TRASPASO_STANDARD", organismo: 120_000, runt: 40_000 },
  { codigo: "CAMBIO_COLOR", tipo: "CAMBIO_COLOR", organismo: 95_000, runt: 20_000 },
];

export const empresaPropia = () => sql("SELECT home_tenant_id FROM identity.users WHERE email = 'e2e.gestor@empresa.local'")[0][0];
export const tipo = (codigo: string) => sql(`SELECT id FROM tramites.procedure_types WHERE code = ${lit(codigo)}`)[0][0];

async function exigir(que: string, r: Promise<{ status: number; texto: string }>) {
  const { status, texto } = await r;
  if (status >= 300) throw new Error(`${que}: HTTP ${status} ${texto}`);
}

export async function ponerServicio(empresa: string, codigo: string, amountCop: number | null) {
  const ruta = `/api/v1/admin/companies/${empresa}/flit-service-tariffs/${ANIO_ACTUAL}`;
  const item = (await llamar("superA", "GET", ruta)).json.items.find((i: { code: string }) => i.code === codigo);
  await exigir("servicio FLIT", llamar("superA", "PUT", ruta, { items: [{ procedureTypeId: item.procedureTypeId, amountCop, rowVersion: item.rowVersion }] }));
}

export async function ponerSoat(amountCop: number | null) {
  const ruta = `/api/v1/admin/plataforma/soat-renewal-tariffs/${ANIO_ACTUAL}`;
  const { classes, bands, items } = (await llamar("superA", "GET", ruta)).json;
  const clase = classes.find((c: { code: string }) => c.code === "CARRO").id;
  const tramo = bands.find((b: { minCc: number; maxCc: number | null; isActive: boolean }) => b.isActive && b.minCc <= 1300 && (b.maxCc ?? 1300) >= 1300).id;
  const actual = items.find((i: { vehicleTariffClassId: string; soatDisplacementBandId: string }) => i.vehicleTariffClassId === clase && i.soatDisplacementBandId === tramo);
  await exigir("tarifa SOAT", llamar("superA", "PUT", ruta, { items: [{ vehicleTariffClassId: clase, soatDisplacementBandId: tramo, amountCop, rowVersion: actual?.rowVersion ?? null }] }));
}

/** Carga el tarifario del organismo con el mismo Excel que subiría un Super Admin. `derechos` cambia el total del traspaso. */
export const ponerOrganismo = (derechos = 210_000, impuesto = "SI", otras: FilaExcel[] = []) =>
  exigir("tarifario", cargar(OT.id, ANIO_ACTUAL, excelLibro(`actual-${derechos}.xlsx`, OT.codigo, ANIO_ACTUAL, [...filas(derechos), ...otras], [
    { concepto: "Estampilla de prueba", valor: 12_000 },
    { concepto: "Recargo por confirmar", aplica: "POR CONFIRMAR", valor: null },
  ], impuesto)));

/** Deja las tarifas del año en curso como las describe `MONTOS`. */
export async function sembrarTarifas() {
  sql(`INSERT INTO admin.tenant_transit_office_grants (tenant_id, transit_office_id)
    SELECT t, ${lit(OT.id)}::uuid FROM unnest(ARRAY[${lit(empresaPropia())}, ${lit(OTRA_EMPRESA)}]::uuid[]) t ON CONFLICT DO NOTHING;`);
  await crearAnio(ANIO_ACTUAL);
  const { json } = await llamar("superA", "GET", "/api/v1/admin/plataforma/soat-displacement-bands");
  if (!json.items.some((b: { isActive: boolean; minCc: number; maxCc: number | null }) => b.isActive && b.minCc <= 1300 && (b.maxCc ?? 1300) >= 1300))
    await exigir("tramo", llamar("superA", "POST", "/api/v1/admin/plataforma/soat-displacement-bands", { code: "E2E_Q", name: "Todos", minCc: 0, maxCc: null }));
  await ponerOrganismo();
  await ponerSoat(MONTOS.soat);
  for (const e of [empresaPropia(), OTRA_EMPRESA]) await ponerServicio(e, "TRASPASO_STANDARD", MONTOS.servicio);
}

export interface TramitePrueba {
  id: string;
  radicado: string;
  placa: string;
  empresa: string;
  comprador: string;
  vendedor: string;
}

let consecutivo = 0;

/**
 * Traspaso de un automóvil con los pasos previos al Resumen completos, para abrir el asistente en él. Placa, documentos y
 * nombres son inventados. `vehiculo` cambia lo que responden los proveedores; por omisión: SOAT vencido, sin comparendos.
 * Fuera de Traspaso no hay vendedor: el dueño es el comprador. Con `vin` el trámite no lleva placa, como una matrícula nueva.
 */
export function crearTramite(o: {
  vehiculo?: Vehiculo; venta?: number | null; estado?: string; empresa?: string; tipo?: string; vendedorNit?: boolean; paso?: string; vin?: string;
} = {}): TramitePrueba {
  consecutivo += 1;
  const n = String((Date.now() + consecutivo) % 100_000).padStart(5, "0");
  const letras = (Number(n) % 676);
  const placa = `Z${String.fromCharCode(65 + Math.floor(letras / 26), 65 + (letras % 26))}${n.slice(2)}`;
  const [comprador, vendedor] = [`9001${n}`, `9002${n}`];
  const empresa = o.empresa ?? empresaPropia();
  const idTipo = tipo(o.tipo ?? "TRASPASO_STANDARD");
  const traspaso = (o.tipo ?? "TRASPASO_STANDARD").startsWith("TRASPASO");
  const dueno = traspaso ? vendedor : comprador;
  ponerVehiculo(o.vin ?? placa, {
    vin: o.vin, clase: "AUTOMOVIL", organismo: OT.nombre, cilindraje: 1300, modelo: 2020, soat: "vencido", fasecolda: 38_000_000, ...o.vehiculo,
  });
  ponerPersona(comprador, []);
  ponerPersona(vendedor, []);
  const actor = (rol: string, entidad: string, doc: string, nit = false) => `INSERT INTO tramites.procedure_instance_actors
      (tenant_id, procedure_instance_id, procedure_entity_id, actor_type, document_type, document_number, full_name, email, phone, metadata, person_type)
    SELECT ${lit(empresa)}, i.id, e.id, ${lit(rol)}, ${lit(nit ? "NIT" : "CC")}, ${lit(doc)}, ${lit(`${rol} ficticio ${n}`)}, ${lit(`${rol}.${n}@prueba.invalid`)}, '3000000000',
      '{"ciudad":"Sabaneta","direccion":"Calle de prueba 1"}', ${lit(nit ? "JURIDICA" : "NATURAL")}
    FROM nuevo i, tramites.procedure_entities e WHERE e.code = ${lit(entidad)}`;
  const documentos = ["compraventa", "paz_salvo", "cedulas", "soat", "rtm", "fur"];
  const [[id, radicado]] = sql(`BEGIN;
    CREATE TEMP TABLE nuevo ON COMMIT DROP AS SELECT uuidv7() AS id;
    INSERT INTO tramites.procedure_instances (id, tenant_id, procedure_type_id, status, transit_office_id, created_by_user_id, external_ref, origin, reference_number, consecutivo, current_step)
      SELECT id, ${lit(empresa)}, ${lit(idTipo)}, 'borrador', ${lit(OT.id)},
        (SELECT id FROM identity.users WHERE email = 'e2e.gestor@empresa.local'), ${lit(`E2E-${n}`)}, NULL, '', NULL, ${lit(o.paso ?? "fur")} FROM nuevo;
    ${actor("comprador", "BUYER", comprador)};
    ${traspaso ? `${actor("vendedor", "OWNER", vendedor, o.vendedorNit)};` : ""}
    INSERT INTO tramites.procedure_instance_field_values (tenant_id, procedure_instance_id, field_key, value_text)
      SELECT ${lit(empresa)}, id, k, v FROM nuevo, (VALUES (${o.vin ? `'vin', ${lit(o.vin)}` : `'plate', ${lit(placa)}`}), ('owner_document_type', ${lit(o.vendedorNit ? "NIT" : "CC")}), ('owner_document_number', ${lit(dueno)}),
        ('vehicle_class', 'AUTOMOVIL'), ('vehicle_year', '2020'), ('vehicle_engine_displacement', '1300'), ('transit_office_name', ${lit(OT.nombre)}), ('transit_office_id', ${lit(OT.id)})) c(k, v);
    ${o.venta === null ? "" : `INSERT INTO tramites.procedure_instance_commercial (tenant_id, procedure_instance_id, valor_venta, causal) SELECT ${lit(empresa)}, id, ${o.venta ?? 40_000_000}, 'COMPRAVENTA' FROM nuevo;`}
    INSERT INTO tramites.procedure_instance_preflight_snapshots (tenant_id, procedure_instance_id, overall, checks) SELECT ${lit(empresa)}, id, 'green', '[]' FROM nuevo;
    INSERT INTO tramites.procedure_instance_prenda (tenant_id, procedure_instance_id, decision) SELECT ${lit(empresa)}, id, 'sin_prenda' FROM nuevo;
    INSERT INTO tramites.procedure_instance_attachments (tenant_id, procedure_instance_id, tipo, filename, mimetype, size_bytes, sha256, storage_path)
      SELECT ${lit(empresa)}, id, t, t || '.pdf', 'application/pdf', 1, repeat('0', 64), 'e2e/' || t FROM nuevo, (SELECT unnest(ARRAY[${documentos.map(lit).join(",")}]) UNION
        SELECT d.code FROM tramites.procedure_document_requirements r JOIN tramites.document_types d ON d.id = r.document_type_id
        WHERE r.is_mandatory AND r.procedure_type_id = ${lit(idTipo)}) x(t);
    INSERT INTO tramites.procedure_instance_biometric_validations (tenant_id, procedure_instance_id, party_role, name, document_type, document_number, email, status, token_hash, expires_at, validated_at, valid_until)
      SELECT ${lit(empresa)}, nuevo.id, a.actor_type, a.full_name, a.document_type, a.document_number, a.email, 'aprobado', md5(random()::text) || md5(random()::text), now() + interval '1 day', now(), now() + interval '30 days'
      FROM nuevo JOIN tramites.procedure_instance_actors a ON a.procedure_instance_id = nuevo.id;
    SELECT i.id, i.reference_number FROM tramites.procedure_instances i JOIN nuevo USING (id);
    COMMIT;`);
  if (o.estado) ponerEstado(id, o.estado);
  return { id, radicado, placa, empresa, comprador, vendedor };
}

/** Cambia el estado como lo haría cualquier camino del sistema: el congelado de la cotización es un trigger. */
export const ponerEstado = (id: string, estado: string) => sql(`UPDATE tramites.procedure_instances SET status = ${lit(estado)} WHERE id = ${lit(id)};`);

export const rutaCotizacion = (id: string) => `/api/v1/tramites/instances/${id}/quote`;

/** Valor de venta, radicado y marcas del consolidado: nada de esto lo cambia cotizar. */
export const datosAjenos = (id: string) => sql(`SELECT c.valor_venta, c.updated_at, i.reference_number, i.status, i.consolidado_wizard_vigente, i.consolidado_maestro_vigente,
    (SELECT md5(string_agg(field_key || '=' || coalesce(value_text, ''), ',' ORDER BY field_key)) FROM tramites.procedure_instance_field_values WHERE procedure_instance_id = i.id)
  FROM tramites.procedure_instances i LEFT JOIN tramites.procedure_instance_commercial c ON c.procedure_instance_id = i.id WHERE i.id = ${lit(id)}`)[0];

export const panel = (p: Page) => p.getByTestId("cotizacion-tramite-panel");

export async function abrirResumen(p: Page, t: TramitePrueba, comoSuperAdmin = false) {
  await p.goto(`/tramites/${t.id}${comoSuperAdmin ? `?t=${t.empresa}` : ""}`);
  await expect(panel(p)).toBeVisible({ timeout: 90_000 });
  // El Resumen guarda la fecha del trámite al abrirse: se espera para no confundirlo con lo que escribe la cotización.
  await p.waitForLoadState("networkidle");
}

export const tarjeta = (p: Page) => p.locator("#detalle-panel-cotizacion");

/** Abre el detalle desde el listado, por la insignia de estado, y va a la pestaña Cotización. */
export async function abrirDetalle(p: Page, t: TramitePrueba) {
  await p.goto("/tramites");
  await p.getByRole("button", { name: `Ver línea de tiempo de ${t.radicado}` }).click({ timeout: 90_000 });
  await p.locator("#detalle-tab-cotizacion").click();
  await expect(tarjeta(p).getByRole("heading", { name: "Cotización", exact: true })).toBeVisible();
}

export const cotizarEnPantalla = (p: Page, zona = panel(p)) =>
  conPeticion(p, "POST", /\/quote$/, () => zona.getByRole("button", { name: /^(Cotizar|Recotizar)$/ }).click());

/** Suma de los rubros calculados, hecha aquí y no con el total que devuelve la API. */
export const sumar = (q: { lines: { status: string; amountCop: number | null }[] }) =>
  q.lines.filter((l) => l.status === "calculated").reduce((s, l) => s + (l.amountCop ?? 0), 0);
export const rubro = (q: { lines: { concept: string; status: string; amountCop: number | null; reasonCode: string | null; warning: string | null }[] }, concepto: string) =>
  q.lines.find((l) => l.concept === concepto)!;
export const pesos = (n: number) => `$ ${n.toLocaleString("es-CO")}`;

export const rutaConciliacion = (id: string) => `${rutaCotizacion(id)}/reconciliations`;

/** Trámite aprobado con su cotización guardada. */
export async function crearAprobado(o?: Parameters<typeof crearTramite>[0]) {
  const t = crearTramite(o);
  const r = await llamar("superA", "POST", rutaCotizacion(t.id), { currentQuoteId: null }, t.empresa);
  if (r.status !== 200) throw new Error(`cotizar: HTTP ${r.status} ${r.texto}`);
  ponerEstado(t.id, "aprobado");
  return { t, cotizacion: r.json };
}

export const conciliar = (t: TramitePrueba, quoteId: string, invoiceAmountCop: number | null, currentReconciliationId: string | null = null, rol: Rol = "superA") =>
  llamar(rol, "POST", rutaConciliacion(t.id), { quoteId, currentReconciliationId, invoiceAmountCop }, t.empresa);

export const conciliacion = (p: Page) => p.getByRole("group", { name: "Conciliación con el organismo" });
