import { API, COMPANIAS, CUENTAS, DOMINIO_CORREO, MARCA } from './entorno';
import { lit, sql } from './db';
import { llamar, sesionSuperAdmin, type Sesion } from './api';

/**
 * Siembra IDEMPOTENTE de los datos FICTICIOS de la suite (todos marcados con «E2E CARGA» / @e2e-carga.local):
 *  - compañías A, B y C (A y B son compañías de gestor; A y C son los clientes X e Y del OT; B es el Z excluido);
 *  - un gestor por compañía A y B y un usuario OT con alcance «específicos» = A y C;
 *  - la política operativa de cada compañía (copia de la de Empresa Demo) para poder crear matrículas.
 * Los trámites NO se siembran aquí: cada prueba crea los suyos (`crearBorradores`), así se puede correr mil veces.
 */

export interface Mundo {
  companias: { A: string; B: string; C: string };
  usuarios: { gestorA: string; gestorB: string; otXY: string };
  /** Organismo de tránsito del OT (Sabaneta) y su tenant. */
  ot: { tenantId: string; officeId: string };
}

const UUID = {
  gestorA: 'e2e0ca00-0000-4000-8000-000000000a01',
  gestorB: 'e2e0ca00-0000-4000-8000-000000000b01',
  otXY: 'e2e0ca00-0000-4000-8000-000000000c01',
};

async function asegurarCompania(sa: Sesion, razon: string, nit: string): Promise<string> {
  const existe = sql(`SELECT id FROM identity.tenants WHERE legal_name = ${lit(razon)} LIMIT 1`);
  if (existe[0]?.[0]) return existe[0][0];
  const r = await llamar<{ id: string }>(sa, 'POST', '/api/v1/admin/companies', {
    cuerpo: { razonSocial: razon, nit, tenantType: 'RENTING' },
  });
  if (r.status !== 201) throw new Error(`crear compañía ${razon}: HTTP ${r.status} ${r.texto}`);
  return r.json.id;
}

function asegurarPolitica(tenantId: string) {
  // Copia la política de Empresa Demo (COMP-0012): sin ella la compañía nueva bloquea las matrículas.
  sql(`
    INSERT INTO admin.tenant_operational_policies (tenant_id, allow_initial_registration, allow_misc_new_vehicles, only_own_vehicles,
      signature_vault_enabled, plate_preassign_enabled, notification_channel, notification_target, payment_methods, runt_provider_strategy,
      runt_failover_timeout_ms, consultation_provider_config, avaluo_provider_config, fines_query_source, validate_soat_with_runt,
      only_own_vehicles_matriculas, only_own_vehicles_otros, block_procedure_family_traspaso, block_procedure_family_otros,
      personalized_documents_enabled, tramite_approved_emails_enabled, tramite_rejected_emails_enabled, tramite_state_email_recipients,
      tramites_module_enabled, comparendos_module_enabled, resoluciones_module_enabled, generate_improntas)
    SELECT ${lit(tenantId)}::uuid, p.allow_initial_registration, p.allow_misc_new_vehicles, p.only_own_vehicles, p.signature_vault_enabled,
      p.plate_preassign_enabled, p.notification_channel, p.notification_target, p.payment_methods, p.runt_provider_strategy,
      p.runt_failover_timeout_ms, p.consultation_provider_config, p.avaluo_provider_config, p.fines_query_source, p.validate_soat_with_runt,
      p.only_own_vehicles_matriculas, p.only_own_vehicles_otros, p.block_procedure_family_traspaso, p.block_procedure_family_otros,
      p.personalized_documents_enabled, p.tramite_approved_emails_enabled, p.tramite_rejected_emails_enabled, p.tramite_state_email_recipients,
      p.tramites_module_enabled, p.comparendos_module_enabled, p.resoluciones_module_enabled, p.generate_improntas
    FROM admin.tenant_operational_policies p
    WHERE p.tenant_id = (SELECT id FROM identity.tenants WHERE code = 'COMP-0012')
      AND NOT EXISTS (SELECT 1 FROM admin.tenant_operational_policies x WHERE x.tenant_id = ${lit(tenantId)}::uuid);`);
}

/** Clona un usuario semilla (misma clave y mismos roles de producto) dentro de `tenantId`. */
function asegurarUsuario(id: string, email: string, nombre: string, tenantId: string, plantilla: string, productos: string[], homeTenant: string | null) {
  sql(`
    INSERT INTO identity.users (id, email, display_name, status, home_tenant_id, created_at)
    SELECT ${lit(id)}::uuid, ${lit(email)}, ${lit(nombre)}, 'active', ${homeTenant ? lit(homeTenant) + '::uuid' : 'NULL'}, now()
    WHERE NOT EXISTS (SELECT 1 FROM identity.users WHERE email = ${lit(email)});
    INSERT INTO security.user_credentials (user_id, password_hash, must_change_password, created_at)
    SELECT u.id, c.password_hash, false, now()
    FROM identity.users u, security.user_credentials c
    WHERE u.email = ${lit(email)} AND c.user_id = (SELECT id FROM identity.users WHERE email = ${lit(plantilla)})
      AND NOT EXISTS (SELECT 1 FROM security.user_credentials x WHERE x.user_id = u.id);
    INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, product_code, assigned_at, created_at)
    SELECT ${lit(tenantId)}::uuid, u.id, a.role_id, a.product_code, now(), now()
    FROM identity.users u, security.user_role_assignments a
    WHERE u.email = ${lit(email)} AND a.user_id = (SELECT id FROM identity.users WHERE email = ${lit(plantilla)})
      AND a.product_code IN (${productos.map(lit).join(',')})
      AND NOT EXISTS (SELECT 1 FROM security.user_role_assignments x WHERE x.user_id = u.id AND x.product_code = a.product_code);`);
}

export async function sembrarMundo(): Promise<Mundo> {
  const sa = await sesionSuperAdmin();
  const A = await asegurarCompania(sa, COMPANIAS.A.razon, COMPANIAS.A.nit);
  const B = await asegurarCompania(sa, COMPANIAS.B.razon, COMPANIAS.B.nit);
  const C = await asegurarCompania(sa, COMPANIAS.C.razon, COMPANIAS.C.nit);
  for (const t of [A, B, C]) asegurarPolitica(t);

  asegurarUsuario(UUID.gestorA, CUENTAS.gestorA.email, `${MARCA} Gestor A`, A, 'admin@empresa.local', ['tramites', 'plataforma'], A);
  asegurarUsuario(UUID.gestorB, CUENTAS.gestorB.email, `${MARCA} Gestor B`, B, 'admin@empresa.local', ['tramites', 'plataforma'], B);

  // OT: tenant y organismo del OT semilla de Sabaneta; el usuario nuevo lo clona (misma clave que admin@empresa.local).
  const ot = sql(`SELECT p.tenant_id, p.transit_office_id FROM admin.transit_office_profiles p
                  WHERE p.tenant_id = (SELECT tenant_id FROM security.user_role_assignments WHERE user_id = (SELECT id FROM identity.users WHERE email = 'otsabaneta@flit.local') AND product_code = 'tramites' LIMIT 1)`)[0];
  if (!ot) throw new Error('No se encontró el OT semilla otsabaneta@flit.local (¿DevelopmentAuthSeeder?).');
  const [otTenant, otOffice] = ot;
  sql(`
    INSERT INTO identity.users (id, email, display_name, status, home_tenant_id, created_at)
    SELECT ${lit(UUID.otXY)}::uuid, ${lit(CUENTAS.otXY.email)}, ${lit(`${MARCA} OT X Y`)}, 'active', (SELECT home_tenant_id FROM identity.users WHERE email = 'otsabaneta@flit.local'), now()
    WHERE NOT EXISTS (SELECT 1 FROM identity.users WHERE email = ${lit(CUENTAS.otXY.email)});
    INSERT INTO security.user_credentials (user_id, password_hash, must_change_password, created_at)
    SELECT u.id, c.password_hash, false, now() FROM identity.users u, security.user_credentials c
    WHERE u.email = ${lit(CUENTAS.otXY.email)} AND c.user_id = (SELECT id FROM identity.users WHERE email = 'admin@empresa.local')
      AND NOT EXISTS (SELECT 1 FROM security.user_credentials x WHERE x.user_id = u.id);
    INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, product_code, assigned_at, created_at)
    SELECT a.tenant_id, u.id, a.role_id, a.product_code, now(), now() FROM identity.users u, security.user_role_assignments a
    WHERE u.email = ${lit(CUENTAS.otXY.email)} AND a.user_id = (SELECT id FROM identity.users WHERE email = 'otsabaneta@flit.local')
      AND NOT EXISTS (SELECT 1 FROM security.user_role_assignments x WHERE x.user_id = u.id AND x.product_code = a.product_code);
    INSERT INTO admin.ot_user_client_scopes (tenant_id, user_id, transit_office_id, mode, created_at, updated_at)
    SELECT ${lit(otTenant)}::uuid, ${lit(UUID.otXY)}::uuid, ${lit(otOffice)}::uuid, 'especificos', now(), now()
    WHERE NOT EXISTS (SELECT 1 FROM admin.ot_user_client_scopes WHERE user_id = ${lit(UUID.otXY)}::uuid AND transit_office_id = ${lit(otOffice)}::uuid);
    UPDATE admin.ot_user_client_scopes SET mode = 'especificos' WHERE user_id = ${lit(UUID.otXY)}::uuid AND mode <> 'especificos';
    INSERT INTO admin.ot_user_client_scope_clients (scope_id, client_tenant_id)
    SELECT s.id, c.id FROM admin.ot_user_client_scopes s, (VALUES (${lit(A)}::uuid), (${lit(C)}::uuid)) AS c(id)
    WHERE s.user_id = ${lit(UUID.otXY)}::uuid AND s.transit_office_id = ${lit(otOffice)}::uuid
      AND NOT EXISTS (SELECT 1 FROM admin.ot_user_client_scope_clients x WHERE x.scope_id = s.id AND x.client_tenant_id = c.id);
    DELETE FROM admin.ot_user_client_scope_clients
     WHERE scope_id = (SELECT id FROM admin.ot_user_client_scopes WHERE user_id = ${lit(UUID.otXY)}::uuid AND transit_office_id = ${lit(otOffice)}::uuid)
       AND client_tenant_id NOT IN (${lit(A)}::uuid, ${lit(C)}::uuid);`);

  return {
    companias: { A, B, C },
    usuarios: { gestorA: UUID.gestorA, gestorB: UUID.gestorB, otXY: UUID.otXY },
    ot: { tenantId: otTenant, officeId: otOffice },
  };
}

export interface Borrador {
  id: string;
  ref: string;
  placa: string;
  tenantId: string;
}

let secuencia = 0;
const tag = () => Date.now().toString(36).toUpperCase();

/**
 * Crea `n` borradores FRESCOS por la API (como Super Admin con la compañía elegida), con placa y VIN ficticios únicos y la
 * marca de la suite. Cada llamada devuelve trámites nuevos: ninguna prueba depende de lo que dejó otra.
 */
export async function crearBorradores(
  sa: Sesion,
  tenantId: string,
  n: number,
  tipo: 'MATRICULA_NUEVA' | 'TRASPASO_STANDARD' | 'LEVANTAMIENTO_PRENDA' = 'MATRICULA_NUEVA',
): Promise<Borrador[]> {
  const salida: Borrador[] = [];
  for (let i = 0; i < n; i++) {
    const r = await llamar<{ id: string; referenceNumber: string }>(sa, 'POST', '/api/v1/tramites/instances', {
      cuerpo: { procedureTypeCode: tipo },
      tenant: tenantId,
    });
    if (r.status !== 201) throw new Error(`crear borrador ${tipo}: HTTP ${r.status} ${r.texto}`);
    secuencia += 1;
    const placa = `E${tag().slice(-3)}${String(secuencia).padStart(2, '0')}`.slice(0, 6).padEnd(6, '0');
    salida.push({ id: r.json.id, ref: r.json.referenceNumber, placa, tenantId });
  }
  if (salida.length > 0) {
    const filas = salida.map((b) => `(${lit(b.id)}::uuid, ${lit(b.placa)}, ${lit(`E2E${b.placa}00000000000`.slice(0, 17))})`).join(',');
    sql(`UPDATE tramites.procedure_instances p SET plate = v.placa, vin = v.vin, vendedor_nombre = ${lit(MARCA)}
         FROM (VALUES ${filas}) AS v(id, placa, vin) WHERE p.id = v.id;`);
  }
  return salida;
}

/** Pasa trámites a «rechazado con subsanación activa» dentro del OT (los únicos que el OT puede cargar). */
export function enviarAlOtEnSubsanacion(ids: string[], officeId: string) {
  if (ids.length === 0) return;
  sql(`UPDATE tramites.procedure_instances SET status = 'rechazado', subsanacion_activa = true, transit_office_id = ${lit(officeId)}::uuid,
         submitted_at = now() WHERE id IN (${ids.map((i) => `${lit(i)}::uuid`).join(',')});`);
}

/** Cambia el estado de un trámite por SQL (simula que otro actor lo movió a mitad del flujo). */
export function forzarEstado(id: string, estado: string, subsanacion = false) {
  sql(`UPDATE tramites.procedure_instances SET status = ${lit(estado)}, subsanacion_activa = ${subsanacion} WHERE id = ${lit(id)}::uuid;`);
}

/** Guarda una decisión de prenda VIGENTE (p. ej. «registrar») en el trámite: su documento pasa a ser cargable. */
export function decisionPrenda(id: string, tenantId: string, decision: "registrar" | "solicitar" | "levantar" = "registrar") {
  const familia = decision === "levantar" ? "levantamiento" : "constitucion";
  sql(`INSERT INTO tramites.procedure_instance_prenda (tenant_id, procedure_instance_id, decision, estado, accion_familia)
       SELECT ${lit(tenantId)}::uuid, ${lit(id)}::uuid, ${lit(decision)}, 'vigente', ${lit(familia)}
       WHERE NOT EXISTS (SELECT 1 FROM tramites.procedure_instance_prenda WHERE procedure_instance_id = ${lit(id)}::uuid AND estado = 'vigente');`);
}

export { API, DOMINIO_CORREO };
