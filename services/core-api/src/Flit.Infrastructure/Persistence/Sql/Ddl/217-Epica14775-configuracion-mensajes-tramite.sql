-- ─────────────────────────────────────────────────────────────────────────────
-- Épica #14775 — Configuración general del muro de mensajes por trámite
-- (OT – Super Admin). ADR-0091 (Propuesto).
--
--   admin.procedure_message_settings        Fila única global: correos del
--                                           Super Admin y límite de caracteres.
--   admin.transit_office_message_recipients Correos por organismo de tránsito
--                                           (1:1 contra catalogs.transit_offices).
--
-- SIN tenant_id ni RLS (deliberado, ADR-0091): es parametrización global de
-- plataforma exclusiva de SuperAdmin, igual que admin.dr_flit_settings (DDL 207)
-- y admin.quipux_settings (DDL 32).
-- IDEMPOTENTE: CREATE IF NOT EXISTS + INSERT ... WHERE NOT EXISTS.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS admin.procedure_message_settings (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_message_settings PRIMARY KEY (id),

    super_admin_emails jsonb NOT NULL DEFAULT '[]'::jsonb,
    max_characters integer NOT NULL DEFAULT 1000,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid NULL,
    updated_at timestamptz NULL,
    updated_by uuid NULL,

    CONSTRAINT ck_procedure_message_settings_emails_array
        CHECK (jsonb_typeof(super_admin_emails) = 'array'),
    CONSTRAINT ck_procedure_message_settings_max_chars
        CHECK (max_characters BETWEEN 1 AND 5000)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_procedure_message_settings_singleton
    ON admin.procedure_message_settings ((true));

DROP TRIGGER IF EXISTS tr_procedure_message_settings_row_version ON admin.procedure_message_settings;
CREATE TRIGGER tr_procedure_message_settings_row_version
    BEFORE UPDATE ON admin.procedure_message_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_procedure_message_settings_audit ON admin.procedure_message_settings;
CREATE TRIGGER tr_procedure_message_settings_audit
    AFTER INSERT OR UPDATE OR DELETE ON admin.procedure_message_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

COMMENT ON TABLE admin.procedure_message_settings IS
    'Épica #14775 (ADR-0091) — configuración general del muro de mensajes por trámite. Fila única global sin tenant_id ni RLS.';
COMMENT ON COLUMN admin.procedure_message_settings.super_admin_emails IS
    '@pii:medium Arreglo JSON de correos del Super Admin que reciben avisos cuando un OT publica en el muro.';
COMMENT ON COLUMN admin.procedure_message_settings.max_characters IS
    'Límite máximo de caracteres permitidos por mensaje al publicar o editar (semilla 1000, rango 1..5000).';
COMMENT ON COLUMN admin.procedure_message_settings.row_version IS
    'Token de concurrencia optimista mantenido por tr_procedure_message_settings_row_version.';

INSERT INTO admin.procedure_message_settings (super_admin_emails, max_characters)
SELECT '[]'::jsonb, 1000
WHERE NOT EXISTS (SELECT 1 FROM admin.procedure_message_settings);

CREATE TABLE IF NOT EXISTS admin.transit_office_message_recipients (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_transit_office_message_recipients PRIMARY KEY (id),

    transit_office_id uuid NOT NULL
        CONSTRAINT fk_to_msg_recipients_transit_office
        REFERENCES catalogs.transit_offices (id) ON DELETE CASCADE ON UPDATE CASCADE,

    emails jsonb NOT NULL DEFAULT '[]'::jsonb,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid NULL,
    updated_at timestamptz NULL,
    updated_by uuid NULL,

    CONSTRAINT ck_to_msg_recipients_emails_array
        CHECK (jsonb_typeof(emails) = 'array')
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_to_msg_recipients_office
    ON admin.transit_office_message_recipients (transit_office_id);

DROP TRIGGER IF EXISTS tr_to_msg_recipients_row_version ON admin.transit_office_message_recipients;
CREATE TRIGGER tr_to_msg_recipients_row_version
    BEFORE UPDATE ON admin.transit_office_message_recipients
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_to_msg_recipients_audit ON admin.transit_office_message_recipients;
CREATE TRIGGER tr_to_msg_recipients_audit
    AFTER INSERT OR UPDATE OR DELETE ON admin.transit_office_message_recipients
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

COMMENT ON TABLE admin.transit_office_message_recipients IS
    'Épica #14775 (ADR-0091) — correos de notificación del muro de mensajes por organismo de tránsito (global, sin tenant_id ni RLS).';
COMMENT ON COLUMN admin.transit_office_message_recipients.emails IS
    '@pii:medium Arreglo JSON de correos del organismo que reciben avisos cuando Super Admin publica en el muro.';
COMMENT ON COLUMN admin.transit_office_message_recipients.row_version IS
    'Token de concurrencia optimista mantenido por tr_to_msg_recipients_row_version.';
