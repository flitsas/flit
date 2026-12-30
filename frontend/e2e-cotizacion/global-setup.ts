import { chromium } from "playwright/test";
import * as crypto from "node:crypto";
import { randomBytes } from "node:crypto";
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { iniciarSesion } from "./api";
import { lit, sql } from "./db";
import { API, CARPETA_AUTH, FRONT, USUARIOS, type Rol } from "./entorno";

// Node 24 lo trae; los tipos de Node del repo aún no.
const { argon2Sync } = crypto as unknown as {
  argon2Sync: (algoritmo: string, opciones: Record<string, string | number | Buffer>) => Buffer;
};

/** Mismo formato y parámetros que `Argon2PasswordHasher` de la API. */
function hashArgon2(password: string): string {
  const nonce = randomBytes(16);
  const hash = argon2Sync("argon2id", { message: password, nonce, parallelism: 4, tagLength: 32, memory: 65536, passes: 3 });
  return `argon2id|${nonce.toString("base64")}|${hash.toString("base64")}`;
}

export default async function globalSetup() {
  for (const url of [`${API}/health`, `${FRONT}/login`]) {
    const r = await fetch(url).catch(() => null);
    if (!r?.ok) throw new Error(`${url} no responde. Levanta la pila: node e2e-cotizacion/levantar.mjs`);
  }
  const password = process.env.E2E_PASSWORD ?? randomBytes(18).toString("base64url");
  mkdirSync(CARPETA_AUTH, { recursive: true });

  // Empieza sin tarifarios: la suite crea sus años, clases, tramos y valores.
  sql(`BEGIN;
    DELETE FROM tramites.procedure_instances WHERE external_ref LIKE 'E2E-%';
    DELETE FROM admin.transit_office_additional_charges; DELETE FROM admin.transit_office_tariff_rows; DELETE FROM admin.transit_office_tariff_imports;
    DELETE FROM admin.transit_office_year_settings; DELETE FROM admin.soat_renewal_tariffs; DELETE FROM admin.company_flit_service_tariffs;
    DELETE FROM catalogs.soat_displacement_bands; DELETE FROM admin.company_tariff_years;
    DELETE FROM catalogs.transit_office_vehicle_class_maps;
    DELETE FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized LIKE 'E2E%';
    DELETE FROM catalogs.vehicle_tariff_classes WHERE code LIKE 'E2E%';
    COMMIT;`);

  // Rol que solo ve trámites, para las pruebas de consulta.
  sql(`INSERT INTO security.roles (code, name, target_entity_type) SELECT 'E2E_Consulta', 'E2E solo consulta', 'COMPANY'
      WHERE NOT EXISTS (SELECT 1 FROM security.roles WHERE code = 'E2E_Consulta');
    INSERT INTO security.role_permissions (role_id, permission_id)
      SELECT r.id, p.id FROM security.roles r JOIN security.permissions p
        ON p.slug IN ('dashboard.read', 'tramites.read', 'matriculas.read', 'traspasos.read', 'otros-tramites.read')
      WHERE r.code = 'E2E_Consulta' ON CONFLICT DO NOTHING;`);

  const navegador = await chromium.launch();
  for (const rol of Object.keys(USUARIOS) as Rol[]) {
    const u = USUARIOS[rol];
    const empresa = "empresa" in u ? lit(u.empresa) + "::uuid" : "(SELECT home_tenant_id FROM identity.users WHERE email = 'radicador@empresa.local')";
    sql(`WITH empresa AS (SELECT ${empresa} AS id),
      nuevo AS (INSERT INTO identity.users (email, display_name, status, home_tenant_id, created_at)
        SELECT ${lit(u.email)}, ${lit(u.nombre)}, 'active', id, now() FROM empresa
        WHERE NOT EXISTS (SELECT 1 FROM identity.users WHERE email = ${lit(u.email)}) RETURNING id, home_tenant_id)
      INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, assigned_at, created_at)
        SELECT n.home_tenant_id, n.id, r.id, now(), now() FROM nuevo n
        JOIN security.roles r ON r.code = ${lit(u.rol)} AND r.target_entity_type = 'COMPANY' AND r.deleted_at IS NULL;
      INSERT INTO security.user_credentials (user_id, password_hash, created_at)
        SELECT id, ${lit(hashArgon2(password))}, now() FROM identity.users WHERE email = ${lit(u.email)}
      ON CONFLICT (user_id) DO UPDATE SET password_hash = EXCLUDED.password_hash, failed_login_attempts = 0;`);

    const ctx = await navegador.newContext();
    const page = await ctx.newPage();
    await page.goto(`${FRONT}/login`, { waitUntil: "networkidle", timeout: 180_000 });
    await page.locator("#login-email").fill(u.email);
    await page.locator("#login-password").fill(password);
    await page.locator('form[aria-label="Iniciar sesión"] button[type=submit]').click();
    await page.waitForURL((x) => !x.pathname.startsWith("/login"), { timeout: 90_000 });
    await ctx.storageState({ path: join(CARPETA_AUTH, `${rol}.json`) });
    await ctx.close();
    writeFileSync(join(CARPETA_AUTH, `${rol}.token`), await iniciarSesion(u.email, password));
  }
  await navegador.close();
}
