-- =============================================================================
-- Épica #15203 · Features #15280–#15287 — cotización de trámite de compañía.
-- Migración: 20261229120000_Epica15203_CotizacionCompania.
-- ADR-0107 (tarifario por plantilla, Propuesto) · ADR-0108 (snapshot fuera de field_values, Propuesto).
--
-- Aditiva: no altera admin.persona_natural_tariffs ni tramites.procedure_instance_commercial.valor_venta.
-- Semilla SIN montos: 5 clases canónicas, mapas RUNT básicos, 34 códigos de plantilla.
-- catalogs.soat_displacement_bands queda VACÍA: los tramos los fija Super Admin / LT (diseño §11.3).
--
-- Excepciones de checklist (documentadas):
--   A4/A10/A11 — tablas globales de plataforma sin tenant_id ni RLS (ADR-0107, precedente
--                ADR-0058 banners y admin.persona_natural_tariffs).
--   A14 — montos en bigint COP (pesos enteros), precedente HU #14071 / ADR-0107; no numeric(15,2).
--   A6  — historial de tarifas, cotizaciones y conciliaciones: se cierra con is_current=false,
--         no se borra (ADR-0107 / ADR-0108). Catálogos sí llevan deleted_at.
--   A3  — admin.company_tariff_years conserva PK uuid (trg_audit_log exige NEW.id); year es UNIQUE.
--
-- UNIQUE del grano de plantilla es PARCIAL (WHERE is_current): reimportar retira filas
-- (is_current=false) y el historial del lote anterior se conserva.
-- Lookup cotizable: is_current AND procedure_type_id IS NOT NULL AND variant = '' AND total_cop > 0.
--
-- Idempotente (IF NOT EXISTS / ON CONFLICT DO NOTHING). Reversible: Down de la migración.
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────
-- F1 · Catálogos globales (A20)
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS catalogs.vehicle_tariff_classes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_vehicle_tariff_classes PRIMARY KEY (id),
    code varchar(40) NOT NULL,
    name varchar(80) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_vehicle_tariff_classes_code UNIQUE (code)
);

CREATE TABLE IF NOT EXISTS catalogs.runt_vehicle_class_maps (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_runt_vehicle_class_maps PRIMARY KEY (id),
    runt_class_normalized varchar(80) NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_runt_vehicle_class_maps_runt UNIQUE (runt_class_normalized),
    CONSTRAINT fk_runt_vehicle_class_maps_vehicle_tariff_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_runt_vehicle_class_maps_class
    ON catalogs.runt_vehicle_class_maps (vehicle_tariff_class_id);

CREATE TABLE IF NOT EXISTS catalogs.transit_office_vehicle_class_maps (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_vehicle_class_maps PRIMARY KEY (id),
    transit_office_id uuid NOT NULL,
    ot_class_normalized varchar(80) NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_transit_office_vehicle_class_maps UNIQUE (transit_office_id, ot_class_normalized),
    CONSTRAINT fk_transit_office_vehicle_class_maps_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_vehicle_class_maps_vehicle_tariff_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_transit_office_vehicle_class_maps_office
    ON catalogs.transit_office_vehicle_class_maps (transit_office_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_vehicle_class_maps_class
    ON catalogs.transit_office_vehicle_class_maps (vehicle_tariff_class_id);

CREATE TABLE IF NOT EXISTS catalogs.ot_tariff_procedure_codes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_ot_tariff_procedure_codes PRIMARY KEY (id),
    code varchar(60) NOT NULL,
    name varchar(150) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_ot_tariff_procedure_codes_code UNIQUE (code)
);

-- Tramos SOAT: estructura lista; CERO filas. Super Admin / LT fijan cortes de cilindraje antes de F3.
CREATE TABLE IF NOT EXISTS catalogs.soat_displacement_bands (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_soat_displacement_bands PRIMARY KEY (id),
    code varchar(40) NOT NULL,
    name varchar(80) NOT NULL,
    min_cc integer NOT NULL,
    max_cc integer,
    is_active boolean NOT NULL DEFAULT true,
    external_refs jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT uq_soat_displacement_bands_code UNIQUE (code),
    CONSTRAINT ck_soat_displacement_bands_range CHECK (min_cc >= 0 AND (max_cc IS NULL OR max_cc >= min_cc))
);

-- ─────────────────────────────────────────────────────────────────────────────
-- F2/F3 · Años y tarifarios de plataforma (globales, salvo servicio FLIT por gestora)
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS admin.company_tariff_years (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_company_tariff_years PRIMARY KEY (id),
    year smallint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_company_tariff_years_year UNIQUE (year),
    CONSTRAINT ck_company_tariff_years_year CHECK (year BETWEEN 2020 AND 2100)
);

CREATE TABLE IF NOT EXISTS admin.transit_office_year_settings (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_year_settings PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    charges_tax_or_semaforizacion boolean NOT NULL DEFAULT false,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_transit_office_year_settings UNIQUE (tariff_year, transit_office_id),
    CONSTRAINT fk_transit_office_year_settings_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_year_settings_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_transit_office_year_settings_year
    ON admin.transit_office_year_settings (tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_year_settings_office
    ON admin.transit_office_year_settings (transit_office_id);

CREATE TABLE IF NOT EXISTS admin.transit_office_tariff_imports (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_tariff_imports PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    source_filename varchar(200) NOT NULL,
    source_title varchar(200) NOT NULL,
    source_office_code varchar(10) NOT NULL,
    status varchar(20) NOT NULL,
    row_count integer NOT NULL DEFAULT 0,
    inserted_count integer NOT NULL DEFAULT 0,
    updated_count integer NOT NULL DEFAULT 0,
    retired_count integer NOT NULL DEFAULT 0,
    confirmed_at timestamptz,
    confirmed_by uuid,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_transit_office_tariff_imports_status
        CHECK (status IN ('preview', 'confirmed', 'rejected')),
    CONSTRAINT ck_transit_office_tariff_imports_counts
        CHECK (row_count >= 0 AND inserted_count >= 0 AND updated_count >= 0 AND retired_count >= 0),
    CONSTRAINT fk_transit_office_tariff_imports_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_imports_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_imports_year
    ON admin.transit_office_tariff_imports (tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_imports_office_year
    ON admin.transit_office_tariff_imports (transit_office_id, tariff_year, created_at DESC);

-- Fila de plantilla. Grano vigente: (año, ot, código plantilla, variante, clase).
-- Historial: is_current=false; el UNIQUE parcial no impide conservar filas retiradas.
CREATE TABLE IF NOT EXISTS admin.transit_office_tariff_rows (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_tariff_rows PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    transit_office_id uuid NOT NULL,
    import_id uuid,
    template_procedure_code varchar(60) NOT NULL,
    procedure_name varchar(150),
    variant varchar(120) NOT NULL DEFAULT '',
    vehicle_tariff_class_id uuid NOT NULL,
    document_name varchar(200),
    flit_type_raw varchar(60) NOT NULL,
    procedure_type_id uuid,
    organism_rights_cop bigint,
    ministry_rights_cop bigint,
    runt_rights_cop bigint,
    cupl_cop bigint,
    license_or_plate_cop bigint,
    plate_species_cop bigint,
    plate_issue_cop bigint,
    provisional_permit_cop bigint,
    taxi_stickers_cop bigint,
    operation_card_cop bigint,
    total_cop bigint,
    concepts_sum_cop bigint,
    control_status varchar(30) NOT NULL,
    source_page varchar(40),
    observation varchar(500),
    is_current boolean NOT NULL DEFAULT true,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_transit_office_tariff_rows_variant_trim
        CHECK (variant = btrim(variant)),
    CONSTRAINT ck_transit_office_tariff_rows_total
        CHECK (total_cop IS NULL OR total_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_concepts_sum
        CHECK (concepts_sum_cop IS NULL OR concepts_sum_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_organism_rights
        CHECK (organism_rights_cop IS NULL OR organism_rights_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_ministry_rights
        CHECK (ministry_rights_cop IS NULL OR ministry_rights_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_runt_rights
        CHECK (runt_rights_cop IS NULL OR runt_rights_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_cupl
        CHECK (cupl_cop IS NULL OR cupl_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_license_or_plate
        CHECK (license_or_plate_cop IS NULL OR license_or_plate_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_plate_species
        CHECK (plate_species_cop IS NULL OR plate_species_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_plate_issue
        CHECK (plate_issue_cop IS NULL OR plate_issue_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_provisional_permit
        CHECK (provisional_permit_cop IS NULL OR provisional_permit_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_taxi_stickers
        CHECK (taxi_stickers_cop IS NULL OR taxi_stickers_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_operation_card
        CHECK (operation_card_cop IS NULL OR operation_card_cop >= 0),
    CONSTRAINT ck_transit_office_tariff_rows_control_status
        CHECK (control_status IN ('OK', 'SIN DESGLOSE', 'TOTAL EN CERO', 'FALTA TOTAL')),
    CONSTRAINT fk_transit_office_tariff_rows_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_imports
        FOREIGN KEY (import_id) REFERENCES admin.transit_office_tariff_imports (id)
        ON DELETE SET NULL ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_procedure_types
        FOREIGN KEY (procedure_type_id) REFERENCES tramites.procedure_types (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_transit_office_tariff_rows_template_codes
        FOREIGN KEY (template_procedure_code) REFERENCES catalogs.ot_tariff_procedure_codes (code)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_transit_office_tariff_rows_grain_current
    ON admin.transit_office_tariff_rows (
        tariff_year, transit_office_id, template_procedure_code, variant, vehicle_tariff_class_id)
    WHERE is_current;

CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_year
    ON admin.transit_office_tariff_rows (tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_office_year
    ON admin.transit_office_tariff_rows (transit_office_id, tariff_year);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_import
    ON admin.transit_office_tariff_rows (import_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_class
    ON admin.transit_office_tariff_rows (vehicle_tariff_class_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_procedure_type
    ON admin.transit_office_tariff_rows (procedure_type_id);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_template_code
    ON admin.transit_office_tariff_rows (template_procedure_code);
CREATE INDEX IF NOT EXISTS ix_transit_office_tariff_rows_lookup
    ON admin.transit_office_tariff_rows (
        tariff_year, transit_office_id, procedure_type_id, vehicle_tariff_class_id)
    WHERE is_current
      AND variant = ''
      AND procedure_type_id IS NOT NULL
      AND total_cop IS NOT NULL
      AND total_cop > 0;

CREATE TABLE IF NOT EXISTS admin.soat_renewal_tariffs (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_soat_renewal_tariffs PRIMARY KEY (id),
    tariff_year smallint NOT NULL,
    vehicle_tariff_class_id uuid NOT NULL,
    soat_displacement_band_id uuid NOT NULL,
    amount_cop bigint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT uq_soat_renewal_tariffs
        UNIQUE (tariff_year, vehicle_tariff_class_id, soat_displacement_band_id),
    CONSTRAINT ck_soat_renewal_tariffs_amount CHECK (amount_cop >= 0),
    CONSTRAINT fk_soat_renewal_tariffs_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_soat_renewal_tariffs_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_soat_renewal_tariffs_bands
        FOREIGN KEY (soat_displacement_band_id) REFERENCES catalogs.soat_displacement_bands (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_soat_renewal_tariffs_year
    ON admin.soat_renewal_tariffs (tariff_year);
CREATE INDEX IF NOT EXISTS ix_soat_renewal_tariffs_class
    ON admin.soat_renewal_tariffs (vehicle_tariff_class_id);
CREATE INDEX IF NOT EXISTS ix_soat_renewal_tariffs_band
    ON admin.soat_renewal_tariffs (soat_displacement_band_id);

CREATE TABLE IF NOT EXISTS admin.company_flit_service_tariffs (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_company_flit_service_tariffs PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    tariff_year smallint NOT NULL,
    procedure_type_id uuid NOT NULL,
    amount_cop bigint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    deleted_at timestamptz,
    deleted_by uuid,
    CONSTRAINT ck_company_flit_service_tariffs_amount CHECK (amount_cop >= 0),
    CONSTRAINT fk_company_flit_service_tariffs_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id)
        ON DELETE RESTRICT ON UPDATE CASCADE,
    CONSTRAINT fk_company_flit_service_tariffs_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_company_flit_service_tariffs_procedure_types
        FOREIGN KEY (procedure_type_id) REFERENCES tramites.procedure_types (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_company_flit_service_tariffs_current
    ON admin.company_flit_service_tariffs (tenant_id, tariff_year, procedure_type_id)
    WHERE deleted_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_company_flit_service_tariffs_tenant_year
    ON admin.company_flit_service_tariffs (tenant_id, tariff_year);
CREATE INDEX IF NOT EXISTS ix_company_flit_service_tariffs_year
    ON admin.company_flit_service_tariffs (tariff_year);
CREATE INDEX IF NOT EXISTS ix_company_flit_service_tariffs_procedure_type
    ON admin.company_flit_service_tariffs (procedure_type_id);

-- ─────────────────────────────────────────────────────────────────────────────
-- F4b/F7 · Snapshot de cotización y conciliación (tenant + RLS)
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_quotes (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quotes PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    procedure_instance_id uuid NOT NULL,
    tariff_year smallint NOT NULL,
    quoted_at timestamptz NOT NULL,
    quoted_by uuid,
    total_cop bigint NOT NULL,
    organism_amount_cop bigint,
    is_current boolean NOT NULL DEFAULT true,
    frozen_at timestamptz,
    runt_class varchar(80),
    vehicle_tariff_class_id uuid,
    transit_office_id uuid,
    appraisal_cop bigint,
    sale_cop bigint,
    sale_below_appraisal boolean NOT NULL DEFAULT false,
    charges_tax_or_semaforizacion boolean NOT NULL DEFAULT false,
    inputs_fingerprint varchar(64),
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_procedure_instance_quotes_total CHECK (total_cop >= 0),
    CONSTRAINT ck_procedure_instance_quotes_organism
        CHECK (organism_amount_cop IS NULL OR organism_amount_cop >= 0),
    CONSTRAINT ck_procedure_instance_quotes_appraisal
        CHECK (appraisal_cop IS NULL OR appraisal_cop >= 0),
    CONSTRAINT ck_procedure_instance_quotes_sale
        CHECK (sale_cop IS NULL OR sale_cop >= 0),
    CONSTRAINT fk_procedure_instance_quotes_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id)
        ON DELETE RESTRICT ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quotes_instances
        FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances (id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quotes_years
        FOREIGN KEY (tariff_year) REFERENCES admin.company_tariff_years (year)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_procedure_instance_quotes_classes
        FOREIGN KEY (vehicle_tariff_class_id) REFERENCES catalogs.vehicle_tariff_classes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_procedure_instance_quotes_transit_offices
        FOREIGN KEY (transit_office_id) REFERENCES catalogs.transit_offices (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_procedure_instance_quotes_current
    ON tramites.procedure_instance_quotes (procedure_instance_id) WHERE is_current;
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quotes_tenant_instance
    ON tramites.procedure_instance_quotes (tenant_id, procedure_instance_id, quoted_at DESC);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quotes_instance
    ON tramites.procedure_instance_quotes (procedure_instance_id);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quotes_year
    ON tramites.procedure_instance_quotes (tariff_year);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quotes_class
    ON tramites.procedure_instance_quotes (vehicle_tariff_class_id);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quotes_office
    ON tramites.procedure_instance_quotes (transit_office_id);

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_quote_lines (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_lines PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    concept varchar(40) NOT NULL,
    status varchar(20) NOT NULL,
    amount_cop bigint,
    label varchar(120) NOT NULL,
    warning varchar(300),
    source_ref varchar(80),
    sort_order smallint NOT NULL,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_procedure_instance_quote_lines_concept
        CHECK (concept IN ('organism', 'retention', 'flit_service', 'soat', 'fines')),
    CONSTRAINT ck_procedure_instance_quote_lines_status
        CHECK (status IN ('calculated', 'unavailable', 'not_applicable')),
    CONSTRAINT ck_procedure_instance_quote_lines_amount
        CHECK (amount_cop IS NULL OR amount_cop >= 0),
    CONSTRAINT fk_procedure_instance_quote_lines_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes (id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quote_lines_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id)
        ON DELETE RESTRICT ON UPDATE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_lines_tenant_quote
    ON tramites.procedure_instance_quote_lines (tenant_id, quote_id);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_lines_quote
    ON tramites.procedure_instance_quote_lines (quote_id);

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_quote_fines (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_fines PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    fine_number varchar(40),
    amount_cop bigint NOT NULL,
    source_kind varchar(20) NOT NULL,
    document_type varchar(10),
    document_number varchar(20),
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_procedure_instance_quote_fines_amount CHECK (amount_cop >= 0),
    CONSTRAINT ck_procedure_instance_quote_fines_source
        CHECK (source_kind IN ('vehicle', 'buyer', 'seller')),
    CONSTRAINT fk_procedure_instance_quote_fines_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes (id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quote_fines_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id)
        ON DELETE RESTRICT ON UPDATE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_fines_tenant_quote
    ON tramites.procedure_instance_quote_fines (tenant_id, quote_id);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_fines_quote
    ON tramites.procedure_instance_quote_fines (quote_id);

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_quote_reconciliations (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_quote_reconciliations PRIMARY KEY (id),
    tenant_id uuid NOT NULL,
    procedure_instance_id uuid NOT NULL,
    quote_id uuid NOT NULL,
    invoice_amount_cop bigint NOT NULL,
    quoted_organism_amount_cop bigint,
    difference_cop bigint,
    is_current boolean NOT NULL DEFAULT true,
    note varchar(500),
    reconciled_at timestamptz NOT NULL DEFAULT now(),
    reconciled_by uuid,
    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_at timestamptz,
    updated_by uuid,
    CONSTRAINT ck_procedure_instance_quote_reconciliations_invoice CHECK (invoice_amount_cop >= 0),
    CONSTRAINT ck_procedure_instance_quote_reconciliations_quoted
        CHECK (quoted_organism_amount_cop IS NULL OR quoted_organism_amount_cop >= 0),
    CONSTRAINT fk_procedure_instance_quote_reconciliations_instances
        FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances (id)
        ON DELETE CASCADE ON UPDATE CASCADE,
    CONSTRAINT fk_procedure_instance_quote_reconciliations_quotes
        FOREIGN KEY (quote_id) REFERENCES tramites.procedure_instance_quotes (id)
        ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_procedure_instance_quote_reconciliations_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants (id)
        ON DELETE RESTRICT ON UPDATE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_procedure_instance_quote_reconciliations_current
    ON tramites.procedure_instance_quote_reconciliations (procedure_instance_id) WHERE is_current;
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_reconciliations_tenant_instance
    ON tramites.procedure_instance_quote_reconciliations (tenant_id, procedure_instance_id, reconciled_at DESC);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_reconciliations_instance
    ON tramites.procedure_instance_quote_reconciliations (procedure_instance_id);
CREATE INDEX IF NOT EXISTS ix_procedure_instance_quote_reconciliations_quote
    ON tramites.procedure_instance_quote_reconciliations (quote_id);

-- ─────────────────────────────────────────────────────────────────────────────
-- RLS (decorativa, patrón DDL 133/217: sin FORCE; Super Admin bypasea)
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE admin.company_flit_service_tariffs ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON admin.company_flit_service_tariffs;
CREATE POLICY tenant_isolation ON admin.company_flit_service_tariffs
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.procedure_instance_quotes ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quotes;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_quotes
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.procedure_instance_quote_lines ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_lines;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_quote_lines
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.procedure_instance_quote_fines ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_fines;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_quote_fines
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.procedure_instance_quote_reconciliations ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_quote_reconciliations;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_quote_reconciliations
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

-- ─────────────────────────────────────────────────────────────────────────────
-- Triggers row_version + audit_log (A16).
-- fines: sin trg_audit_log (document_number @pii:high no debe copiarse a audit.audit_logs).
-- ─────────────────────────────────────────────────────────────────────────────

DROP TRIGGER IF EXISTS tr_company_tariff_years_row_version ON admin.company_tariff_years;
CREATE TRIGGER tr_company_tariff_years_row_version BEFORE UPDATE ON admin.company_tariff_years
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_company_tariff_years_audit ON admin.company_tariff_years;
CREATE TRIGGER tr_company_tariff_years_audit AFTER INSERT OR UPDATE OR DELETE ON admin.company_tariff_years
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_transit_office_year_settings_row_version ON admin.transit_office_year_settings;
CREATE TRIGGER tr_transit_office_year_settings_row_version BEFORE UPDATE ON admin.transit_office_year_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_transit_office_year_settings_audit ON admin.transit_office_year_settings;
CREATE TRIGGER tr_transit_office_year_settings_audit AFTER INSERT OR UPDATE OR DELETE ON admin.transit_office_year_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_transit_office_tariff_imports_row_version ON admin.transit_office_tariff_imports;
CREATE TRIGGER tr_transit_office_tariff_imports_row_version BEFORE UPDATE ON admin.transit_office_tariff_imports
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_transit_office_tariff_imports_audit ON admin.transit_office_tariff_imports;
CREATE TRIGGER tr_transit_office_tariff_imports_audit AFTER INSERT OR UPDATE OR DELETE ON admin.transit_office_tariff_imports
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_transit_office_tariff_rows_row_version ON admin.transit_office_tariff_rows;
CREATE TRIGGER tr_transit_office_tariff_rows_row_version BEFORE UPDATE ON admin.transit_office_tariff_rows
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_transit_office_tariff_rows_audit ON admin.transit_office_tariff_rows;
CREATE TRIGGER tr_transit_office_tariff_rows_audit AFTER INSERT OR UPDATE OR DELETE ON admin.transit_office_tariff_rows
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_soat_renewal_tariffs_row_version ON admin.soat_renewal_tariffs;
CREATE TRIGGER tr_soat_renewal_tariffs_row_version BEFORE UPDATE ON admin.soat_renewal_tariffs
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_soat_renewal_tariffs_audit ON admin.soat_renewal_tariffs;
CREATE TRIGGER tr_soat_renewal_tariffs_audit AFTER INSERT OR UPDATE OR DELETE ON admin.soat_renewal_tariffs
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_company_flit_service_tariffs_row_version ON admin.company_flit_service_tariffs;
CREATE TRIGGER tr_company_flit_service_tariffs_row_version BEFORE UPDATE ON admin.company_flit_service_tariffs
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_company_flit_service_tariffs_audit ON admin.company_flit_service_tariffs;
CREATE TRIGGER tr_company_flit_service_tariffs_audit AFTER INSERT OR UPDATE OR DELETE ON admin.company_flit_service_tariffs
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_procedure_instance_quotes_row_version ON tramites.procedure_instance_quotes;
CREATE TRIGGER tr_procedure_instance_quotes_row_version BEFORE UPDATE ON tramites.procedure_instance_quotes
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_procedure_instance_quotes_audit ON tramites.procedure_instance_quotes;
CREATE TRIGGER tr_procedure_instance_quotes_audit AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_instance_quotes
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_procedure_instance_quote_lines_row_version ON tramites.procedure_instance_quote_lines;
CREATE TRIGGER tr_procedure_instance_quote_lines_row_version BEFORE UPDATE ON tramites.procedure_instance_quote_lines
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_procedure_instance_quote_lines_audit ON tramites.procedure_instance_quote_lines;
CREATE TRIGGER tr_procedure_instance_quote_lines_audit AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_instance_quote_lines
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_procedure_instance_quote_fines_row_version ON tramites.procedure_instance_quote_fines;
CREATE TRIGGER tr_procedure_instance_quote_fines_row_version BEFORE UPDATE ON tramites.procedure_instance_quote_fines
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_row_version
    ON tramites.procedure_instance_quote_reconciliations;
CREATE TRIGGER tr_procedure_instance_quote_reconciliations_row_version
    BEFORE UPDATE ON tramites.procedure_instance_quote_reconciliations
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();
DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_audit
    ON tramites.procedure_instance_quote_reconciliations;
CREATE TRIGGER tr_procedure_instance_quote_reconciliations_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_instance_quote_reconciliations
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

-- ─────────────────────────────────────────────────────────────────────────────
-- Comentarios (incluye PII)
-- ─────────────────────────────────────────────────────────────────────────────

COMMENT ON TABLE catalogs.vehicle_tariff_classes IS
    'Épica #15203 F1 — clases canónicas de tarifario de compañía (CARRO, MOTO, MOTOCARRO, REMOLQUE, MAQUINARIA). Catálogo global A20. Sin PII.';
COMMENT ON TABLE catalogs.runt_vehicle_class_maps IS
    'Épica #15203 F1 — mapa clase RUNT normalizada → clase canónica de tarifario. Catálogo global A20.';
COMMENT ON TABLE catalogs.transit_office_vehicle_class_maps IS
    'Épica #15203 F1 — mapa etiqueta de clase del organismo → clase canónica. Catálogo global A20.';
COMMENT ON TABLE catalogs.ot_tariff_procedure_codes IS
    'Épica #15203 F2 — códigos de trámite de la plantilla OT (distintos de tramites.procedure_types.code). Catálogo global A20.';
COMMENT ON TABLE catalogs.soat_displacement_bands IS
    'Épica #15203 F3 — tramos fijos de cilindraje SOAT. Semilla VACÍA: Super Admin / LT fijan los cortes antes de F3. No inventar tramos.';
COMMENT ON COLUMN catalogs.soat_displacement_bands.max_cc IS
    'Tope superior inclusive. NULL = sin tope superior.';

COMMENT ON TABLE admin.company_tariff_years IS
    'Épica #15203 — cabecera de año calendario America/Bogota. Crear el año no inserta tarifas. Global sin tenant_id (ADR-0107 / ADR-0058).';
COMMENT ON TABLE admin.transit_office_year_settings IS
    'Épica #15203 F2 — flag impuesto/semaforización por organismo × año. No viene en la plantilla. Global sin tenant_id (ADR-0107).';
COMMENT ON TABLE admin.transit_office_tariff_imports IS
    'Épica #15203 F2 — lote de carga de plantilla (preview|confirmed|rejected). Historial; el xlsx no se guarda como blob. Global sin tenant_id (ADR-0107).';
COMMENT ON TABLE admin.transit_office_tariff_rows IS
    'Épica #15203 F2 — fila de plantilla de 21 columnas. Grano vigente UNIQUE parcial WHERE is_current. Lookup cotizable: procedure_type_id NOT NULL, variant vacío, total_cop > 0, is_current. Montos bigint COP (A14, ADR-0107). Global sin tenant_id.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.variant IS
    'Variante de plantilla. Vacía se guarda como cadena vacía, nunca NULL. Solo variant = '''' entra al lookup de cotización.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.flit_type_raw IS
    'Texto original de TIPO EN FLIT: código real, SIN TIPO ACTIVO o VARIANTE.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.procedure_type_id IS
    'NULL si flit_type_raw no es un tramites.procedure_types.code. SIN TIPO ACTIVO no cotiza hasta existir el tipo.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.total_cop IS
    'TOTAL de la plantilla en pesos enteros. NULL = FALTA TOTAL. 0 = TOTAL EN CERO. Lookup exige total_cop > 0.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.is_current IS
    'true = fila vigente del tarifario. Reimportar marca false las ausentes y conserva el historial.';
COMMENT ON COLUMN admin.transit_office_tariff_rows.organism_rights_cop IS
    'Concepto de plantilla en pesos. NULL = NO APLICA (no se convierte a 0).';
COMMENT ON TABLE admin.soat_renewal_tariffs IS
    'Épica #15203 F3 — prima de renovación SOAT por año × clase × tramo. Sin semilla de montos. Global sin tenant_id (ADR-0107).';
COMMENT ON TABLE admin.company_flit_service_tariffs IS
    'Épica #15203 F3 — servicio FLIT de la gestora por año × tipo. tenant_id + RLS. Sin valor por defecto.';

COMMENT ON TABLE tramites.procedure_instance_quotes IS
    'Épica #15203 F4b — snapshot de cotización de compañía. Una is_current por instancia. Historial sin soft-delete (ADR-0108). No escribe field_values ni valor_venta.';
COMMENT ON COLUMN tramites.procedure_instance_quotes.runt_class IS
    '@pii:low — clase RUNT hidratada del vehículo cotizado.';
COMMENT ON COLUMN tramites.procedure_instance_quotes.sale_cop IS
    'Copia de lectura de valor_venta al cotizar. No sustituye tramites.procedure_instance_commercial.valor_venta.';
COMMENT ON TABLE tramites.procedure_instance_quote_lines IS
    'Épica #15203 F4b — rubros del snapshot (organism|retention|flit_service|soat|fines). Append-only.';
COMMENT ON TABLE tramites.procedure_instance_quote_fines IS
    'Épica #15203 F4b — comparendos persistidos en el snapshot. Sin trg_audit_log: document_number es PII alta.';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.fine_number IS
    '@pii:medium — número de comparendo. NULL = sin número; se suma igual.';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_type IS
    'Tipo de documento del actor (CC, CE, NIT, PAS, TI, PPT). NULL si source_kind = vehicle.';
COMMENT ON COLUMN tramites.procedure_instance_quote_fines.document_number IS
    '@pii:high — número de documento del comprador o vendedor (Ley 1581). NULL si source_kind = vehicle.';
COMMENT ON TABLE tramites.procedure_instance_quote_reconciliations IS
    'Épica #15203 F7 — conciliación factura organismo vs rubro organismo de la cotización vigente. Historial is_current (ADR-0108).';

-- ─────────────────────────────────────────────────────────────────────────────
-- Semilla F1/F2 — SIN montos. ON CONFLICT DO NOTHING: no pisa ediciones posteriores.
-- ─────────────────────────────────────────────────────────────────────────────

INSERT INTO catalogs.vehicle_tariff_classes (id, code, name, is_active, external_refs)
VALUES
    ('01981520-0001-7c03-8000-000000000001'::uuid, 'CARRO',      'Carro',      true, '{}'::jsonb),
    ('01981520-0001-7c03-8000-000000000002'::uuid, 'MOTO',       'Moto',       true, '{}'::jsonb),
    ('01981520-0001-7c03-8000-000000000003'::uuid, 'MOTOCARRO',  'Motocarro',  true, '{}'::jsonb),
    ('01981520-0001-7c03-8000-000000000004'::uuid, 'REMOLQUE',   'Remolque',   true, '{}'::jsonb),
    ('01981520-0001-7c03-8000-000000000005'::uuid, 'MAQUINARIA', 'Maquinaria', true, '{}'::jsonb)
ON CONFLICT (code) DO NOTHING;

INSERT INTO catalogs.runt_vehicle_class_maps (runt_class_normalized, vehicle_tariff_class_id, is_active, external_refs)
SELECT v.runt_class_normalized, c.id, true, '{}'::jsonb
  FROM (VALUES
        ('AUTOMOVIL',                 'CARRO'),
        ('CAMIONETA',                 'CARRO'),
        ('CAMPERO',                   'CARRO'),
        ('CAMION',                    'CARRO'),
        ('BUS',                       'CARRO'),
        ('BUSETA',                    'CARRO'),
        ('MICROBUS',                  'CARRO'),
        ('MOTOCICLETA',               'MOTO'),
        ('MOTOCARRO',                 'MOTOCARRO'),
        ('REMOLQUE',                  'REMOLQUE'),
        ('SEMIREMOLQUE',              'REMOLQUE'),
        ('REMOLQUE Y SEMIRREMOLQUE',  'REMOLQUE'),
        ('TRACTOR',                   'MAQUINARIA'),
        ('MAQUINARIA AGRICOLA',       'MAQUINARIA'),
        ('MAQUINARIA CONSTRUCCION',   'MAQUINARIA'),
        ('MAQUINARIA INDUSTRIAL',     'MAQUINARIA')
       ) AS v(runt_class_normalized, class_code)
  JOIN catalogs.vehicle_tariff_classes c ON c.code = v.class_code
ON CONFLICT (runt_class_normalized) DO NOTHING;

INSERT INTO catalogs.ot_tariff_procedure_codes (id, code, name, is_active, external_refs)
VALUES
    ('01981520-0002-7c03-8000-000000000001'::uuid, 'BLINDAJE',                      'Blindaje',                         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000002'::uuid, 'CAMBIO_CARROCERIA',             'Cambio de carrocería',             true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000003'::uuid, 'CAMBIO_COLOR',                  'Cambio de color',                  true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000004'::uuid, 'CAMBIO_GPS',                    'Cambio de GPS',                    true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000005'::uuid, 'CAMBIO_MOTOR',                  'Cambio de motor',                  true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000006'::uuid, 'CAMBIO_PLACAS',                 'Cambio de placas',                 true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000007'::uuid, 'CAMBIO_SERVICIO',               'Cambio de servicio',               true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000008'::uuid, 'CANCELACION_MATRICULA',         'Cancelación de matrícula',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000009'::uuid, 'CERTIFICADO_PROPIEDAD',         'Certificado de propiedad',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000a'::uuid, 'CERTIFICADO_TRADICION',         'Certificado de tradición',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000b'::uuid, 'CONVERSION_GAS',                'Conversión a gas',                 true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000c'::uuid, 'DESMONTE_BLINDAJE',             'Desmonte de blindaje',             true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000d'::uuid, 'DUPLICADO_LICENCIA_TRANSITO',   'Duplicado de licencia de tránsito', true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000e'::uuid, 'DUPLICADO_PLACAS',              'Duplicado de placas',              true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000000f'::uuid, 'INSCRIPCION_PRENDA',            'Inscripción de prenda',            true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000010'::uuid, 'LEVANTAMIENTO_PRENDA',          'Levantamiento de prenda',          true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000011'::uuid, 'MATRICULA_CON_PRENDA',          'Matrícula con prenda',             true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000012'::uuid, 'MATRICULA_IMPORTACION',         'Matrícula de importación',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000013'::uuid, 'MATRICULA_INICIAL',             'Matrícula inicial',                true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000014'::uuid, 'MODIFICACION_ACREEDOR',         'Modificación de acreedor',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000015'::uuid, 'RADICACION_CUENTA',             'Radicación de cuenta',             true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000016'::uuid, 'REGISTRO_RECUPERACION',         'Registro de recuperación',         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000017'::uuid, 'REGRABACION_CHASIS',            'Regrabación de chasis',            true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000018'::uuid, 'REGRABACION_GENERAL',           'Regrabación general',              true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000019'::uuid, 'REGRABACION_MOTOR',             'Regrabación de motor',             true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001a'::uuid, 'REGRABACION_VIN',               'Regrabación de VIN',               true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001b'::uuid, 'REMATRICULA',                   'Rematrícula',                      true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001c'::uuid, 'RENOVACION_LICENCIA_TRANSITO',  'Renovación de licencia de tránsito', true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001d'::uuid, 'REPOTENCIACION',                'Repotenciación',                   true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001e'::uuid, 'TRANSFORMACION',                'Transformación',                   true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-00000000001f'::uuid, 'TRASLADO_CUENTA',               'Traslado de cuenta',               true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000020'::uuid, 'TRASPASO',                      'Traspaso',                         true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000021'::uuid, 'TRASPASO_ADJUDICACION',         'Traspaso por adjudicación',        true, '{}'::jsonb),
    ('01981520-0002-7c03-8000-000000000022'::uuid, 'TRASPASO_INDETERMINADO',        'Traspaso indeterminado',           true, '{}'::jsonb)
ON CONFLICT (code) DO NOTHING;

-- catalogs.soat_displacement_bands: sin INSERT. Hueco documentado (diseño §11.3).
-- catalogs.transit_office_vehicle_class_maps: sin semilla; cada OT nombra distinto.
-- admin.company_tariff_years / tarifas / SOAT / servicio FLIT: sin semilla de montos ni de año.
