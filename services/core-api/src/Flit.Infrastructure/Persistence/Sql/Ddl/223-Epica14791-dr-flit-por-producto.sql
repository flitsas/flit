-- =============================================================================
-- Épica #14791 · HU #14924 (Feature #14919) — interruptor de DR. FLIT por producto de la suite.
-- Migración: 20261221120000_Epica14791_DrFlitPorProducto. ADR-0103.
--
-- 1. admin.dr_flit_settings_productos: una fila por producto (tramites, comparendos, diagnostico, flotas,
--    impuestos, iruc, plataforma). Reemplaza a la fila única admin.dr_flit_settings (HU #14771), que queda sin
--    uso y no se borra. Sin tenant_id ni RLS: global de plataforma, igual que dr_flit_settings.
--    PK id uuid (trg_audit_log escribe NEW.id en audit.audit_logs.record_id) y UNIQUE (product_code).
--    Backfill: tramites = valor actual de dr_flit_settings (false si no hay fila); el resto false. ON CONFLICT
--    DO NOTHING: correrlo dos veces no pisa lo que el SuperAdmin ya cambió.
-- 2. dr_flit.support_cases.product_code: producto desde el que se radicó el caso (del token, nunca del body).
--    NOT NULL DEFAULT 'tramites': en PostgreSQL 11+ un DEFAULT constante es solo catálogo (no reescribe la tabla
--    ni dispara tr_support_cases_audit), y los casos anteriores eran todos de Trámites. El CHECK se agrega NOT VALID
--    y se valida justo después, en la MISMA transacción de la migración (EF no la parte): no ahorra bloqueo; se
--    mantiene por convención (DDL 172). La tabla es chica.
-- IDEMPOTENTE: se puede correr más de una vez.
-- =============================================================================

CREATE TABLE IF NOT EXISTS admin.dr_flit_settings_productos (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_dr_flit_settings_productos PRIMARY KEY (id),

    product_code varchar(20) NOT NULL,
    CONSTRAINT uq_dr_flit_settings_productos_product_code UNIQUE (product_code),
    CONSTRAINT ck_dr_flit_settings_productos_product_code
        CHECK (product_code IN ('tramites', 'comparendos', 'diagnostico', 'flotas', 'impuestos', 'iruc', 'plataforma')),

    -- false = DR. FLIT apagado en ese producto: sin FAB/panel y 403 dr_flit_disabled en el servidor.
    ui_enabled boolean NOT NULL DEFAULT false,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz,
    updated_by uuid
);

DROP TRIGGER IF EXISTS tr_dr_flit_settings_productos_row_version ON admin.dr_flit_settings_productos;
CREATE TRIGGER tr_dr_flit_settings_productos_row_version
  BEFORE UPDATE ON admin.dr_flit_settings_productos
  FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_dr_flit_settings_productos_audit ON admin.dr_flit_settings_productos;
CREATE TRIGGER tr_dr_flit_settings_productos_audit
  AFTER INSERT OR UPDATE OR DELETE ON admin.dr_flit_settings_productos
  FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

COMMENT ON TABLE admin.dr_flit_settings_productos IS
  'Épica #14791 (HU #14924) — interruptor de DR. FLIT por producto de la suite. Una fila por producto. Global de plataforma: sin tenant_id ni RLS. Sin fila = apagado.';
COMMENT ON COLUMN admin.dr_flit_settings_productos.product_code IS
  'Código del producto: igual a ProductCodes y al aud del token. Caja y Persona Natural quedan fuera.';
COMMENT ON COLUMN admin.dr_flit_settings_productos.ui_enabled IS
  'true = DR. FLIT disponible en el producto; false = oculto y rechazado en el servidor (403 dr_flit_disabled).';
COMMENT ON COLUMN admin.dr_flit_settings_productos.row_version IS
  'Token de concurrencia optimista. Lo incrementa tr_dr_flit_settings_productos_row_version.';
COMMENT ON COLUMN admin.dr_flit_settings_productos.updated_by IS
  'SuperAdmin que hizo el último cambio. NULL en las filas sembradas.';

INSERT INTO admin.dr_flit_settings_productos (product_code, ui_enabled)
SELECT p.code,
       CASE WHEN p.code = 'tramites'
            THEN COALESCE((SELECT s.ui_enabled FROM admin.dr_flit_settings s ORDER BY s.created_at LIMIT 1), false)
            ELSE false END
  FROM (VALUES ('tramites'), ('comparendos'), ('diagnostico'), ('flotas'), ('impuestos'), ('iruc'), ('plataforma')) AS p(code)
ON CONFLICT (product_code) DO NOTHING;

ALTER TABLE dr_flit.support_cases
    ADD COLUMN IF NOT EXISTS product_code varchar(20) NOT NULL DEFAULT 'tramites';

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_support_cases_product_code'
                   AND conrelid = 'dr_flit.support_cases'::regclass) THEN
        ALTER TABLE dr_flit.support_cases
            ADD CONSTRAINT ck_support_cases_product_code
            CHECK (product_code IN ('tramites', 'comparendos', 'diagnostico', 'flotas', 'impuestos', 'iruc', 'plataforma')) NOT VALID;
    END IF;
END $$;

ALTER TABLE dr_flit.support_cases VALIDATE CONSTRAINT ck_support_cases_product_code;

COMMENT ON COLUMN dr_flit.support_cases.product_code IS
  'Épica #14791 (HU #14923) — producto desde el que se radicó el caso. Sale del token (aud), nunca del body. Los casos anteriores son de Trámites.';
