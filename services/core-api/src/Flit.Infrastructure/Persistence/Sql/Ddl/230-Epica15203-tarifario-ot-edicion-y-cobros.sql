-- =============================================================================
-- Épica #15203 · Feature #15281 · HU #15316 — tarifario del organismo: origen y retiro de filas,
-- avisos del lote de importación y cobros adicionales.
-- Migración: 20261229130000_Epica15203_TarifarioOtEdicionYCobros. Depende del DDL 229.
-- ADR-0107 (tarifario por plantilla, Propuesto).
--
-- Excepciones de checklist (las mismas del DDL 229):
--   A4/A10/A11 — admin.transit_office_additional_charges es global de plataforma: sin tenant_id ni RLS.
--   A14 — importes en bigint COP (pesos enteros); la tasa de un porcentaje es numeric(9,6).
--   A6  — el retiro es lógico con is_current=false y retired_at/retired_by, no con deleted_at.
--
-- Antes de añadir restricciones comprueba los datos existentes y se detiene con un mensaje claro
-- (sin mostrar importes) si alguno no cumple. No corrige ni borra datos.
--
-- Idempotente. Reversible: Down de la migración (los REVISAR pasan a OK y ese dato se pierde).
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────
-- Comprobación previa de los datos existentes
-- ─────────────────────────────────────────────────────────────────────────────

DO $$
DECLARE
    v_count bigint;
BEGIN
    SELECT count(*) INTO v_count
    FROM admin.transit_office_tariff_rows
    WHERE GREATEST(total_cop, organism_rights_cop, ministry_rights_cop, runt_rights_cop, cupl_cop,
                   license_or_plate_cop, plate_species_cop, plate_issue_cop, provisional_permit_cop,
                   taxi_stickers_cop, operation_card_cop) > 999999999999;
    IF v_count > 0 THEN
        RAISE EXCEPTION 'DDL 230: % fila(s) de admin.transit_office_tariff_rows tienen un importe fuera del rango 0 a 999999999999. Corregirlas antes de migrar.', v_count;
    END IF;

    SELECT count(*) INTO v_count
    FROM (
        SELECT 1
        FROM admin.transit_office_tariff_rows
        WHERE is_current AND variant = '' AND procedure_type_id IS NOT NULL
        GROUP BY tariff_year, transit_office_id, procedure_type_id, vehicle_tariff_class_id
        HAVING count(*) > 1
    ) d;
    IF v_count > 0 THEN
        RAISE EXCEPTION 'DDL 230: hay % combinaciones con varias filas base vigentes para el mismo tipo FLIT y clase. Dejar una sola antes de migrar.', v_count;
    END IF;
END $$;

-- ─────────────────────────────────────────────────────────────────────────────
-- Filas: origen, retiro, control REVISAR y rango de importes (C-5)
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE admin.transit_office_tariff_rows
    ADD COLUMN IF NOT EXISTS origin varchar(20) NOT NULL DEFAULT 'import',
    ADD COLUMN IF NOT EXISTS retired_at timestamptz,
    ADD COLUMN IF NOT EXISTS retired_by uuid,
    ADD COLUMN IF NOT EXISTS retired_by_import_id uuid;

ALTER TABLE admin.transit_office_tariff_rows
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_origin,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_retired,
    DROP CONSTRAINT IF EXISTS fk_transit_office_tariff_rows_retired_by_import,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_control_status,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_total,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_organism_rights,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_ministry_rights,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_runt_rights,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_cupl,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_license_or_plate,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_plate_species,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_plate_issue,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_provisional_permit,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_taxi_stickers,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_rows_operation_card;

ALTER TABLE admin.transit_office_tariff_rows
    ADD CONSTRAINT ck_transit_office_tariff_rows_origin
        CHECK (origin IN ('import', 'manual', 'import_edited')),
    ADD CONSTRAINT ck_transit_office_tariff_rows_retired
        CHECK (NOT (is_current AND retired_at IS NOT NULL)),
    ADD CONSTRAINT fk_transit_office_tariff_rows_retired_by_import
        FOREIGN KEY (retired_by_import_id) REFERENCES admin.transit_office_tariff_imports (id)
        ON DELETE SET NULL ON UPDATE RESTRICT,
    ADD CONSTRAINT ck_transit_office_tariff_rows_control_status
        CHECK (control_status IN ('OK', 'SIN DESGLOSE', 'TOTAL EN CERO', 'FALTA TOTAL', 'REVISAR')),
    ADD CONSTRAINT ck_transit_office_tariff_rows_total
        CHECK (total_cop IS NULL OR total_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_organism_rights
        CHECK (organism_rights_cop IS NULL OR organism_rights_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_ministry_rights
        CHECK (ministry_rights_cop IS NULL OR ministry_rights_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_runt_rights
        CHECK (runt_rights_cop IS NULL OR runt_rights_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_cupl
        CHECK (cupl_cop IS NULL OR cupl_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_license_or_plate
        CHECK (license_or_plate_cop IS NULL OR license_or_plate_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_plate_species
        CHECK (plate_species_cop IS NULL OR plate_species_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_plate_issue
        CHECK (plate_issue_cop IS NULL OR plate_issue_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_provisional_permit
        CHECK (provisional_permit_cop IS NULL OR provisional_permit_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_taxi_stickers
        CHECK (taxi_stickers_cop IS NULL OR taxi_stickers_cop BETWEEN 0 AND 999999999999),
    ADD CONSTRAINT ck_transit_office_tariff_rows_operation_card
        CHECK (operation_card_cop IS NULL OR operation_card_cop BETWEEN 0 AND 999999999999);

CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_retired_by_import
    ON admin.transit_office_tariff_rows (retired_by_import_id);

-- H-6: un solo precio base vigente por año, organismo, tipo FLIT y clase; el lookup deja de elegir al azar.
CREATE UNIQUE INDEX IF NOT EXISTS uq_transit_office_tariff_rows_type_class_current
    ON admin.transit_office_tariff_rows (
        tariff_year, transit_office_id, procedure_type_id, vehicle_tariff_class_id)
    WHERE is_current AND variant = '' AND procedure_type_id IS NOT NULL;

-- ─────────────────────────────────────────────────────────────────────────────
-- Lotes: formato, conteos propios, marca de impuesto, huella y avisos
-- ─────────────────────────────────────────────────────────────────────────────

-- Los conteos se rellenan desde las filas SOLO al crear las columnas: repetir el script después de editar
-- filas cambiaría el historial del lote (H-8).
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'admin' AND table_name = 'transit_office_tariff_imports'
          AND column_name = 'sin_tipo_activo_count') THEN
        ALTER TABLE admin.transit_office_tariff_imports
            ADD COLUMN sin_tipo_activo_count integer NOT NULL DEFAULT 0,
            ADD COLUMN variante_count integer NOT NULL DEFAULT 0,
            ADD COLUMN control_no_ok_count integer NOT NULL DEFAULT 0;

        UPDATE admin.transit_office_tariff_imports i
        SET sin_tipo_activo_count = c.sin_tipo,
            variante_count = c.variante,
            control_no_ok_count = c.control_no_ok
        FROM (
            SELECT import_id,
                   count(*) FILTER (WHERE flit_type_raw = 'SIN TIPO ACTIVO') AS sin_tipo,
                   count(*) FILTER (WHERE flit_type_raw = 'VARIANTE' OR variant <> '') AS variante,
                   count(*) FILTER (WHERE control_status <> 'OK') AS control_no_ok
            FROM admin.transit_office_tariff_rows
            WHERE import_id IS NOT NULL
            GROUP BY import_id
        ) c
        WHERE c.import_id = i.id
          AND (c.sin_tipo > 0 OR c.variante > 0 OR c.control_no_ok > 0);
    END IF;
END $$;

ALTER TABLE admin.transit_office_tariff_imports
    ADD COLUMN IF NOT EXISTS source_format varchar(20) NOT NULL DEFAULT 'single_sheet',
    ADD COLUMN IF NOT EXISTS tipo_no_reconocido_count integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS manual_updated_count integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS manual_retired_count integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS additional_charge_count integer,
    ADD COLUMN IF NOT EXISTS file_tax_flag varchar(20),
    ADD COLUMN IF NOT EXISTS base_fingerprint varchar(64),
    ADD COLUMN IF NOT EXISTS preview_notices jsonb NOT NULL DEFAULT '{}'::jsonb;

ALTER TABLE admin.transit_office_tariff_imports
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_source_format,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_file_tax_flag,
    DROP CONSTRAINT IF EXISTS ck_transit_office_tariff_imports_counts;

ALTER TABLE admin.transit_office_tariff_imports
    ADD CONSTRAINT ck_transit_office_tariff_imports_source_format
        CHECK (source_format IN ('single_sheet', 'workbook')),
    ADD CONSTRAINT ck_transit_office_tariff_imports_file_tax_flag
        CHECK (file_tax_flag IS NULL OR file_tax_flag IN ('SI', 'NO', 'POR_CONFIRMAR')),
    ADD CONSTRAINT ck_transit_office_tariff_imports_counts
        CHECK (row_count >= 0 AND inserted_count >= 0 AND updated_count >= 0 AND retired_count >= 0
            AND sin_tipo_activo_count >= 0 AND variante_count >= 0 AND control_no_ok_count >= 0
            AND tipo_no_reconocido_count >= 0 AND manual_updated_count >= 0 AND manual_retired_count >= 0
            AND (additional_charge_count IS NULL OR additional_charge_count >= 0));

-- ─────────────────────────────────────────────────────────────────────────────
-- Cobros adicionales (D-3): aviso por organismo y año; no suman en el total
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS admin.transit_office_additional_charges (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_additional_charges PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    import_id uuid,
    concept varchar(120) NOT NULL,
    concept_normalized varchar(120) NOT NULL,
    applies varchar(20) NOT NULL,
    procedures_text varchar(300) NOT NULL DEFAULT '',
    vehicle_tariff_class_id uuid,
    value_type varchar(30) NOT NULL,
    amount_cop bigint,
    rate numeric(9,6),
    observation varchar(500),
    origin varchar(20) NOT NULL DEFAULT 'import',
    is_current boolean NOT NULL DEFAULT true,
    retired_at timestamptz,
    retired_by uuid,
    retired_by_import_id uuid,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_transit_office_additional_charges_applies
        CHECK (applies IN ('SI', 'NO_APLICA', 'POR_CONFIRMAR')),
    CONSTRAINT ck_transit_office_additional_charges_value_type
        CHECK (value_type IN ('FIJO', 'POR_ANIO', 'PORCENTAJE_AVALUO', 'SEGUN_LIQUIDACION')),
    CONSTRAINT ck_transit_office_additional_charges_amount
        CHECK (amount_cop IS NULL OR amount_cop BETWEEN 0 AND 999999999999),
    CONSTRAINT ck_transit_office_additional_charges_rate
        CHECK (rate IS NULL OR rate BETWEEN 0 AND 1),
    CONSTRAINT ck_transit_office_additional_charges_value CHECK (
        (amount_cop IS NULL OR value_type IN ('FIJO', 'POR_ANIO'))
        AND (rate IS NULL OR value_type = 'PORCENTAJE_AVALUO')
        AND (applies <> 'NO_APLICA' OR (amount_cop IS NULL AND rate IS NULL))),
    CONSTRAINT ck_transit_office_additional_charges_no_retention
        CHECK (concept_normalized NOT LIKE 'RETENCION EN LA FUENTE%'),
    CONSTRAINT ck_transit_office_additional_charges_origin
        CHECK (origin IN ('import', 'manual', 'import_edited')),
    CONSTRAINT ck_transit_office_additional_charges_retired
        CHECK (NOT (is_current AND retired_at IS NOT NULL)),
    CONSTRAINT fk_transit_office_additional_charges_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_additional_charges_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_additional_charges_imports
        FOREIGN KEY (import_id) REFERENCES admin.transit_office_tariff_imports (id)
        ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_additional_charges_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_additional_charges_retired_by_import
        FOREIGN KEY (retired_by_import_id) REFERENCES admin.transit_office_tariff_imports (id)
        ON DELETE SET NULL ON UPDATE RESTRICT
);

-- Clase NULL = todas; el uuid cero la hace comparable para que «todas» no se repita.
CREATE UNIQUE INDEX IF NOT EXISTS uq_transit_office_additional_charges_current
    ON admin.transit_office_additional_charges (
        tariff_year, transit_office_id, concept_normalized, upper(procedures_text),
        COALESCE(vehicle_tariff_class_id, '00000000-0000-0000-0000-000000000000'::uuid))
    WHERE is_current;

CREATE INDEX IF NOT EXISTS ix_transit_office_additional_charges_year
    ON admin.transit_office_additional_charges (tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_additional_charges_office_year
    ON admin.transit_office_additional_charges (transit_office_id, tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_additional_charges_import
    ON admin.transit_office_additional_charges (import_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_additional_charges_class
    ON admin.transit_office_additional_charges (vehicle_tariff_class_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_additional_charges_retired_by_import
    ON admin.transit_office_additional_charges (retired_by_import_id);

DROP TRIGGER IF EXISTS tr_transit_office_additional_charges_row_version ON admin.transit_office_additional_charges;
CREATE TRIGGER tr_transit_office_additional_charges_row_version BEFORE UPDATE ON admin.transit_office_additional_charges
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_transit_office_additional_charges_audit ON admin.transit_office_additional_charges;
CREATE TRIGGER tr_transit_office_additional_charges_audit AFTER INSERT OR UPDATE OR DELETE ON admin.transit_office_additional_charges
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

-- ─────────────────────────────────────────────────────────────────────────────
-- Comentarios
-- ─────────────────────────────────────────────────────────────────────────────

COMMENT ON COLUMN admin.transit_office_tariff_rows.origin IS
    'import (importada), manual (creada en la interfaz) o import_edited (importada y editada).';
COMMENT ON COLUMN admin.transit_office_tariff_rows.retired_at IS
    'Momento en que dejó de ser vigente. NULL con is_current=false: fila de un preview sin confirmar, o retirada antes del DDL 230.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.retired_by_import_id IS
    'Lote que la retiró o reemplazó. NULL con retired_at: retiro manual.';
COMMENT ON COLUMN admin.transit_office_tariff_imports.additional_charge_count IS
    'Cobros adicionales del archivo. NULL = el archivo no trae esa hoja y los cobros vigentes no se tocan.';
COMMENT ON COLUMN admin.transit_office_tariff_imports.file_tax_flag IS
    'Marca de impuesto o semaforización del archivo: SI, NO o POR_CONFIRMAR. NULL = el formato no la trae.';
COMMENT ON COLUMN admin.transit_office_tariff_imports.base_fingerprint IS
    'SHA-256 del estado vigente al crear el preview. Distinta o NULL al confirmar = lote obsoleto.';
COMMENT ON COLUMN admin.transit_office_tariff_imports.preview_notices IS
    'Avisos del preview: hoja, fila, columna y código. Único contenido de celdas admitido: tipos FLIT no reconocidos, recortados a 60 caracteres y 50 valores.';
COMMENT ON TABLE admin.transit_office_additional_charges IS
    'Épica #15203 F2 — cobros adicionales por organismo y año, solo como aviso: no suman en el total. Retiro lógico con is_current. Global sin tenant_id (ADR-0107). Sin PII.';
COMMENT ON COLUMN admin.transit_office_additional_charges.concept_normalized IS
    'Concepto en mayúsculas, sin tildes ni espacios repetidos. La retención en la fuente no se guarda: la calcula el motor.';
COMMENT ON COLUMN admin.transit_office_additional_charges.procedures_text IS
    'Trámites a los que aplica, en texto libre. No permite filtrar por trámite.';
COMMENT ON COLUMN admin.transit_office_additional_charges.vehicle_tariff_class_id IS
    'Clase a la que aplica. NULL = todas.';
COMMENT ON COLUMN admin.transit_office_additional_charges.rate IS
    'Fracción sobre el avalúo: 0.01 = 1 %. Solo con value_type PORCENTAJE_AVALUO.';
