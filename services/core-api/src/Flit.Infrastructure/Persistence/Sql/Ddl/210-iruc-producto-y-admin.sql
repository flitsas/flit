-- =============================================================================
-- Épica #14780 (IRUC) — producto 'iruc' y rol admin_iruc.
-- Migración: 20261204120000_Epica14780_IrucAdminProducto.
--
-- Qué hace:
--   1. Producto 'iruc' en platform.products (antes solo existía en bases locales cargadas a mano).
--   2. Rol de sistema admin_iruc (COMPANY, producto 'iruc'), igual que admin_comparendos (DDL 126).
--   3. Asigna admin_iruc a los AdminCompany activos que aún no lo tienen. El disparador
--      tr_ura_mirror_product_admins (DDL 126) lo hará solo para los AdminCompany que se creen después,
--      porque recorre platform.products.
--
-- Sin esto, un Administrador de Compañía con IRUC encendido recibe 403 PRODUCT_ROLE_REQUIRED.
-- Idempotente (ON CONFLICT / NOT EXISTS) y reversible (Down en la migración).
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 1. Producto iruc
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO platform.products (code, name, icon, status, sort_order)
VALUES ('iruc', 'IRUC', 'file-text', 'active', 70)
ON CONFLICT (code) DO NOTHING;

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 2. Rol admin_iruc
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO security.roles (code, name, description, is_system, is_active, target_entity_type, product_code)
SELECT 'admin_iruc', 'Administrador IRUC',
       'Administra IRUC en la empresa. Acompaña siempre a AdminCompany (Épica #14780, DDL 210).', true, true, 'COMPANY',
       'iruc'
 WHERE NOT EXISTS (
       SELECT 1 FROM security.roles r
        WHERE r.code = 'admin_iruc' AND r.target_entity_type = 'COMPANY' AND r.tenant_id IS NULL AND r.deleted_at IS NULL);

-- ─────────────────────────────────────────────────────────────────────────────────────────────
-- 3. AdminCompany activo ⇒ admin_iruc (los que falten)
-- ─────────────────────────────────────────────────────────────────────────────────────────────
INSERT INTO security.user_role_assignments (tenant_id, user_id, role_id, assigned_at)
SELECT a.tenant_id, a.user_id, pa.id, now()
  FROM security.user_role_assignments a
  JOIN security.roles ac ON ac.id = a.role_id AND ac.code = 'AdminCompany' AND ac.target_entity_type = 'COMPANY'
  JOIN security.roles pa ON pa.code = 'admin_iruc' AND pa.target_entity_type = 'COMPANY'
                         AND pa.is_system AND pa.deleted_at IS NULL
 WHERE a.deleted_at IS NULL
   AND NOT EXISTS (
       SELECT 1 FROM security.user_role_assignments x
        WHERE x.user_id = a.user_id AND x.tenant_id = a.tenant_id
          AND x.product_code = 'iruc' AND x.deleted_at IS NULL);
