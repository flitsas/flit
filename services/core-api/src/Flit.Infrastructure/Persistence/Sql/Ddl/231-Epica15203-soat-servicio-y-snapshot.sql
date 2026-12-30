-- =============================================================================
-- Épica #15203 · Features #15282 y #15284 · HU #15298 (snapshot: #15304–#15306).
-- Tramos y primas SOAT, máximos del servicio FLIT, snapshot de la cotización y su congelado.
-- Migración: 20261229140000_Epica15203_SoatServicioYSnapshot. Depende de los DDL 229 y 230.
-- ADR-0107 (tarifario) y ADR-0108 (snapshot), ambos Propuesto.
--
-- Excepciones de checklist (las mismas del DDL 229):
--   A4/A10/A11 — catalogs.soat_displacement_bands y admin.soat_renewal_tariffs son globales: sin tenant_id ni RLS.
--   A14 — importes en bigint COP (pesos enteros).
--   A16 — tramites.procedure_instance_quote_fines sigue SIN auditoría (número de comparendo).
-- No cambia ninguna política RLS.
--
-- Los CHECK, el EXCLUDE y los índices únicos validan las filas existentes: si alguna no cumple, la
-- migración se detiene sin dejar nada a medias. Ningún código escribía estas tablas antes de este script.
--
-- Idempotente. Reversible: Down de la migración (ver allí qué datos se pierden).
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────
-- Tramos SOAT: concurrencia, auditoría y sin traslapes entre activos
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE catalogs.soat_displacement_bands
    ADD COLUMN IF NOT EXISTS row_version bigint NOT NULL DEFAULT 0;

ALTER TABLE catalogs.soat_displacement_bands
    DROP CONSTRAINT IF EXISTS ck_soat_displacement_bands_max,
    DROP CONSTRAINT IF EXISTS ex_soat_displacement_bands_overlap;
ALTER TABLE catalogs.soat_displacement_bands
    ADD CONSTRAINT ck_soat_displacement_bands_max
        CHECK (min_cc <= 99999 AND (max_cc IS NULL OR max_cc <= 99999)),
    ADD CONSTRAINT ex_soat_displacement_bands_overlap
        EXCLUDE USING gist (int4range(min_cc, max_cc, '[]') WITH &&)
        WHERE (is_active AND deleted_at IS NULL);

DROP TRIGGER IF EXISTS tr_soat_displacement_bands_row_version ON catalogs.soat_displacement_bands;
CREATE TRIGGER tr_soat_displacement_bands_row_version BEFORE UPDATE ON catalogs.soat_displacement_bands
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_soat_displacement_bands_audit ON catalogs.soat_displacement_bands;
CREATE TRIGGER tr_soat_displacement_bands_audit AFTER INSERT OR UPDATE OR DELETE ON catalogs.soat_displacement_bands
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

-- ─────────────────────────────────────────────────────────────────────────────
-- Primas SOAT con borrado lógico (CF-4) y máximos de importe (C-5)
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE admin.soat_renewal_tariffs
    ADD COLUMN IF NOT EXISTS deleted_at timestamptz,
    ADD COLUMN IF NOT EXISTS deleted_by uuid;

ALTER TABLE admin.soat_renewal_tariffs
    DROP CONSTRAINT IF EXISTS uq_soat_renewal_tariffs,
    DROP CONSTRAINT IF EXISTS ck_soat_renewal_tariffs_amount;
ALTER TABLE admin.soat_renewal_tariffs
    ADD CONSTRAINT ck_soat_renewal_tariffs_amount CHECK (amount_cop BETWEEN 1 AND 999999999999);

CREATE UNIQUE INDEX IF NOT EXISTS uq_soat_renewal_tariffs_current
    ON admin.soat_renewal_tariffs (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id)
    WHERE deleted_at IS NULL;

ALTER TABLE admin.company_flit_service_tariffs
    DROP CONSTRAINT IF EXISTS ck_company_flit_service_tariffs_amount;
ALTER TABLE admin.company_flit_service_tariffs
    ADD CONSTRAINT ck_company_flit_service_tariffs_amount CHECK (amount_cop BETWEEN 0 AND 999999999999);

-- ─────────────────────────────────────────────────────────────────────────────
-- Snapshot: el año puede no tener cabecera, una línea por rubro y máximos (CF-5)
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE tramites.procedure_instance_quotes
    DROP CONSTRAINT IF EXISTS fk_procedure_instance_quotes_years,
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quotes_year,
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quotes_max;
ALTER TABLE tramites.procedure_instance_quotes
    ADD CONSTRAINT ck_procedure_instance_quotes_year CHECK (tariff_year BETWEEN 2020 AND 2100),
    ADD CONSTRAINT ck_procedure_instance_quotes_max CHECK (
        total_cop <= 999999999999
        AND (organism_amount_cop IS NULL OR organism_amount_cop <= 999999999999)
        AND (appraisal_cop IS NULL OR appraisal_cop <= 999999999999)
        AND (sale_cop IS NULL OR sale_cop <= 999999999999));

ALTER TABLE tramites.procedure_instance_quote_lines
    ADD COLUMN IF NOT EXISTS reason_code varchar(60),
    ADD COLUMN IF NOT EXISTS detail jsonb NOT NULL DEFAULT '{}'::jsonb;

ALTER TABLE tramites.procedure_instance_quote_lines
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_status_amount,
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_max,
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_lines_detail;
ALTER TABLE tramites.procedure_instance_quote_lines
    ADD CONSTRAINT ck_procedure_instance_quote_lines_status_amount CHECK (
        (status = 'calculated' AND amount_cop IS NOT NULL AND reason_code IS NULL)
        OR (status <> 'calculated' AND amount_cop IS NULL AND reason_code IS NOT NULL)),
    ADD CONSTRAINT ck_procedure_instance_quote_lines_max
        CHECK (amount_cop IS NULL OR amount_cop <= 999999999999),
    ADD CONSTRAINT ck_procedure_instance_quote_lines_detail
        CHECK (jsonb_typeof(detail) = 'object' AND octet_length(detail::text) <= 262144);

CREATE UNIQUE INDEX IF NOT EXISTS uq_procedure_instance_quote_lines_concept
    ON tramites.procedure_instance_quote_lines (quote_id, concept);

ALTER TABLE tramites.procedure_instance_quote_fines
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_fines_max,
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_fines_sin_documento;
ALTER TABLE tramites.procedure_instance_quote_fines
    ADD CONSTRAINT ck_procedure_instance_quote_fines_max CHECK (amount_cop <= 999999999999),
    ADD CONSTRAINT ck_procedure_instance_quote_fines_sin_documento
        CHECK (document_type IS NULL AND document_number IS NULL);
-- Un comparendo sin valor se guarda sin valor, nunca en 0.
ALTER TABLE tramites.procedure_instance_quote_fines
    ALTER COLUMN amount_cop DROP NOT NULL;

-- ─────────────────────────────────────────────────────────────────────────────
-- Congelado: por cualquier camino que cambie el estado del trámite (SF-22)
-- ─────────────────────────────────────────────────────────────────────────────

-- SECURITY INVOKER con RLS sin FORCE: si se activa FORCE o cambia el rol, revisar; el UPDATE tocaría 0 filas sin avisar.
CREATE OR REPLACE FUNCTION tramites.trg_freeze_procedure_instance_quote() RETURNS trigger
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status = 'borrador' AND NEW.status <> 'borrador' THEN
        UPDATE tramites.procedure_instance_quotes SET frozen_at = now(), updated_at = now()
         WHERE procedure_instance_id = NEW.id AND is_current AND frozen_at IS NULL;
    ELSIF OLD.status <> 'borrador' AND NEW.status = 'borrador' THEN
        UPDATE tramites.procedure_instance_quotes SET frozen_at = NULL, updated_at = now()
         WHERE procedure_instance_id = NEW.id AND is_current AND frozen_at IS NOT NULL;
    END IF;
    RETURN NULL;
END $$;

-- El disparador bloquea la tabla de trámites y Flit.Api migra al arrancar: si no la obtiene en 5 s, la migración falla
-- en vez de dejar en espera a los demás. Desplegar en horario de poco uso.
SET LOCAL lock_timeout = '5s';
DROP TRIGGER IF EXISTS tr_procedure_instances_freeze_quote ON tramites.procedure_instances;
CREATE TRIGGER tr_procedure_instances_freeze_quote AFTER UPDATE OF status ON tramites.procedure_instances
    FOR EACH ROW WHEN (OLD.status IS DISTINCT FROM NEW.status)
    EXECUTE FUNCTION tramites.trg_freeze_procedure_instance_quote();

-- Tras un Down y un Up: alcanza los cambios de estado que hubo sin el disparador.
UPDATE tramites.procedure_instance_quotes q SET frozen_at = now(), updated_at = now()
  FROM tramites.procedure_instances i
 WHERE i.id = q.procedure_instance_id AND q.is_current AND q.frozen_at IS NULL AND i.status <> 'borrador';
UPDATE tramites.procedure_instance_quotes q SET frozen_at = NULL, updated_at = now()
  FROM tramites.procedure_instances i
 WHERE i.id = q.procedure_instance_id AND q.is_current AND q.frozen_at IS NOT NULL AND i.status = 'borrador';

-- ─────────────────────────────────────────────────────────────────────────────
-- Comentarios
-- ─────────────────────────────────────────────────────────────────────────────

COMMENT ON COLUMN admin.soat_renewal_tariffs.deleted_by IS
    'Quién retiró la prima. Es la única traza del autor: audit.audit_logs no lo guarda.';
COMMENT ON COLUMN tramites.procedure_instance_quotes.tariff_year IS
    'Año de America/Bogota al cotizar. Sin FK: el año puede no tener cabecera y los rubros quedan No disponible.';
COMMENT ON COLUMN tramites.procedure_instance_quotes.frozen_at IS
    'La pone y la quita tr_procedure_instances_freeze_quote cuando el trámite sale de borrador o vuelve a él. No cambia updated_by: quién movió el trámite está en su historial de estados.';
COMMENT ON COLUMN tramites.procedure_instance_quote_lines.reason_code IS
    'Código estable del motivo. Obligatorio si el rubro no está calculado; NULL si lo está.';
COMMENT ON COLUMN tramites.procedure_instance_quote_lines.detail IS
    'Desglose sin datos personales, hasta 256 KiB. La tabla se audita completa en audit.audit_logs.';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.amount_cop IS
    'NULL = la fuente no dio un valor válido. No suma y deja el rubro No disponible.';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_type IS
    'Siempre NULL: el snapshot no guarda documentos (CHECK).';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_number IS
    '@pii:high — siempre NULL: el snapshot no guarda documentos (CHECK, Ley 1581).';
