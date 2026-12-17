-- =============================================================================
-- ADR-0102 (Flotas) — producto 'flotas' y rol admin_flotas.
-- Migración: 20261216120000_Flotas_AdminProducto.
--
-- Qué hace:
--   1. Producto 'flotas' en platform.products (antes solo existía en bases locales cargadas a mano).
--   2. Rol de sistema admin_flotas (COMPANY, producto 'flotas'), igual que admin_comparendos (DDL 126).
--   3. Asigna admin_flotas a los AdminCompany activos que aún no lo tienen. El disparador
--      tr_ura_mirror_product_admins (DDL 126) lo hará solo para los AdminCompany que se creen después,
--      porque recorre platform.products.
--
-- Sin esto, un Administrador de Compañía con Flotas encendido recibe 403 PRODUCT_ROLE_REQUIRED.
-- Idempotente (ON CONFLICT / NOT EXISTS) y reversible (Down en la migración).
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 1. Producto flotas
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO platform.products (code, name, icon, status, sort_order)
VALUES ('flotas', 'Flotas', 'truck', 'active', 80)
ON CONFLICT (code) DO NOTHING;

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 2. Rol admin_flotas
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO security.roles (code, name, description, is_system, is_active, target_entity_type, product_code)
SELECT 'admin_flotas', 'Administrador Flotas',
       'Administra Flotas en la empresa. Acompaña siempre a AdminCompany (ADR-0102, DDL 222).', true, true, 'COMPANY',
       'flotas'
 WHERE NOT EXISTS (
       SELECT 1 FROM security.roles r
        WHERE r.code = 'admin_flotas' AND r.target_entity_type = 'COMPANY' AND r.tenant_id IS NULL AND r.deleted_at IS NULL);

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 3. AdminCompany activo ⇒ admin_flotas (los que falten)
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, assigned_at)
SELECT a.tenant_id, a.user_id, pa.id, now()
  FROM security.user_role_assignments a
  JOIN security.roles ac ON ac.id = a.role_id AND ac.code = 'AdminCompany' AND ac.target_entity_type = 'COMPANY'
  JOIN security.roles pa ON pa.code = 'admin_flotas' AND pa.target_entity_type = 'COMPANY'
                         AND pa.is_system AND pa.deleted_at IS NULL
 WHERE a.deleted_at IS NULL
   AND NOT EXISTS (
       SELECT 1 FROM security.user_role_assignments x
        WHERE x.user_id = a.user_id AND x.tenant_id = a.tenant_id
          AND x.product_code = 'flotas' AND x.deleted_at IS NULL);
