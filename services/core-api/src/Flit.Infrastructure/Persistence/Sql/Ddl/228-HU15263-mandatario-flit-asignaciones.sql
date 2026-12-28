-- HU #15263 (Épica #15144 Mandatarios) — compañías asignadas al Mandatario de FLIT.
-- Migración: 20261228140000_HU15263_MandatarioFlitAsignaciones.
--
-- Qué hace (ADITIVO; no toca los vínculos ni las asociaciones de los mandatarios existentes):
--   admin.flit_mandatary_assignments, con a lo sumo UNA asignación activa por compañía. La baja no borra la fila.
--   La auditoría va en admin.tenant_config_audit_logs a nombre de la compañía.
-- Sin RLS, como admin.mandate_signer_companies: solo la escribe el Super Admin y la lectura se acota en la aplicación.
-- Idempotente.

CREATE TABLE IF NOT EXISTS admin.flit_mandatary_assignments (
    id                uuid        NOT NULL DEFAULT uuidv7(),
    company_tenant_id uuid        NOT NULL,
    mandate_signer_id uuid        NOT NULL,
    is_active         boolean     NOT NULL DEFAULT true,
    assigned_at       timestamptz NOT NULL DEFAULT now(),
    assigned_by       uuid        NULL,
    removed_at        timestamptz NULL,
    removed_by        uuid        NULL,
    CONSTRAINT pk_flit_mandatary_assignments PRIMARY KEY (id),
    CONSTRAINT fk_flit_mandatary_assignments_company
        FOREIGN KEY (company_tenant_id) REFERENCES identity.tenants (id) ON DELETE RESTRICT,
    CONSTRAINT fk_flit_mandatary_assignments_signer
        FOREIGN KEY (mandate_signer_id) REFERENCES admin.mandate_signers (id) ON DELETE RESTRICT,
    CONSTRAINT ck_flit_mandatary_assignments_removed CHECK (is_active = (removed_at IS NULL))
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_flit_mandatary_assignments_company
    ON admin.flit_mandatary_assignments (company_tenant_id)
    WHERE is_active;

CREATE INDEX IF NOT EXISTS ix_flit_mandatary_assignments_signer
    ON admin.flit_mandatary_assignments (mandate_signer_id);

COMMENT ON TABLE admin.flit_mandatary_assignments IS
    'HU15263 · Compañías en las que firma el Mandatario de FLIT (una activa por compañía).';
