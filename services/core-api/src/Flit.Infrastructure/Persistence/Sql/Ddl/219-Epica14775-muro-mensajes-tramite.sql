-- ─────────────────────────────────────────────────────────────────────────────
-- Épica #14775 — Muro de mensajes por trámite (OT – Super Admin). ADR-0091.
--
--   tramites.procedure_instance_messages          Hilo anclado al trámite/radicado.
--   tramites.procedure_instance_message_revisions Historial append-only de ediciones.
--   tramites.procedure_message_email_dispatches   Cola/outbox de avisos por correo
--                                                 con UNIQUE(message_id) (sin duplicar).
--
-- IDEMPOTENTE: CREATE IF NOT EXISTS + DROP/CREATE de políticas y triggers.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_messages (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_messages PRIMARY KEY (id),

    tenant_id uuid NOT NULL
        CONSTRAINT fk_pi_messages_tenant
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    procedure_instance_id uuid NOT NULL
        CONSTRAINT fk_pi_messages_procedure_instance
        REFERENCES tramites.procedure_instances (id) ON DELETE CASCADE ON UPDATE CASCADE,

    transit_office_id uuid NOT NULL
        CONSTRAINT fk_pi_messages_transit_office
        REFERENCES catalogs.transit_offices (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    author_side varchar(16) NOT NULL,
    author_user_id uuid NOT NULL
        CONSTRAINT fk_pi_messages_author_user
        REFERENCES identity.users (id) ON DELETE RESTRICT ON UPDATE CASCADE,
    author_display_name varchar(200) NOT NULL,

    body text NOT NULL,
    is_edited boolean NOT NULL DEFAULT false,
    edited_at timestamptz NULL,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid NULL,
    updated_at timestamptz NULL,
    updated_by uuid NULL,
    deleted_at timestamptz NULL,
    deleted_by uuid NULL,

    CONSTRAINT ck_pi_messages_author_side CHECK (author_side IN ('SUPER_ADMIN', 'OT')),
    CONSTRAINT ck_pi_messages_body_nonempty CHECK (length(btrim(body)) > 0)
);

CREATE INDEX IF NOT EXISTS ix_pi_messages_tenant_instance_created
    ON tramites.procedure_instance_messages (tenant_id, procedure_instance_id, created_at ASC)
    WHERE deleted_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_pi_messages_office_instance
    ON tramites.procedure_instance_messages (transit_office_id, procedure_instance_id, created_at ASC)
    WHERE deleted_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_pi_messages_author_user
    ON tramites.procedure_instance_messages (tenant_id, author_user_id);

COMMENT ON TABLE tramites.procedure_instance_messages IS
    'Épica #14775 — mensajes del muro por trámite entre organismo de tránsito (OT) y Super Admin. Nada se borra.';
COMMENT ON COLUMN tramites.procedure_instance_messages.author_display_name IS
    '@pii:low Nombre visible del autor al momento de publicar.';
COMMENT ON COLUMN tramites.procedure_instance_messages.body IS
    '@pii:low Contenido operativo del mensaje anclado al radicado.';

ALTER TABLE tramites.procedure_instance_messages ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_messages;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_messages
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

DROP TRIGGER IF EXISTS tr_pi_messages_row_version ON tramites.procedure_instance_messages;
CREATE TRIGGER tr_pi_messages_row_version
    BEFORE UPDATE ON tramites.procedure_instance_messages
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_pi_messages_audit ON tramites.procedure_instance_messages;
CREATE TRIGGER tr_pi_messages_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_instance_messages
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_message_revisions (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_instance_message_revisions PRIMARY KEY (id),

    tenant_id uuid NOT NULL
        CONSTRAINT fk_pi_msg_revisions_tenant
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    message_id uuid NOT NULL
        CONSTRAINT fk_pi_msg_revisions_message
        REFERENCES tramites.procedure_instance_messages (id) ON DELETE CASCADE ON UPDATE CASCADE,

    revision_number integer NOT NULL,
    previous_body text NOT NULL,
    previous_recorded_at timestamptz NOT NULL,
    edited_at timestamptz NOT NULL DEFAULT now(),
    edited_by uuid NOT NULL
        CONSTRAINT fk_pi_msg_revisions_edited_by
        REFERENCES identity.users (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid NULL,
    updated_at timestamptz NULL,
    updated_by uuid NULL,
    deleted_at timestamptz NULL,
    deleted_by uuid NULL,

    CONSTRAINT ck_pi_msg_revisions_number CHECK (revision_number >= 1),
    CONSTRAINT ck_pi_msg_revisions_body_nonempty CHECK (length(btrim(previous_body)) > 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_pi_msg_revisions_number
    ON tramites.procedure_instance_message_revisions (message_id, revision_number);

CREATE INDEX IF NOT EXISTS ix_pi_msg_revisions_tenant_message
    ON tramites.procedure_instance_message_revisions (tenant_id, message_id, revision_number ASC);

CREATE INDEX IF NOT EXISTS ix_pi_msg_revisions_edited_by
    ON tramites.procedure_instance_message_revisions (tenant_id, edited_by);

COMMENT ON TABLE tramites.procedure_instance_message_revisions IS
    'Épica #14775 — historial append-only de textos previos conservados al editar mensajes del muro.';
COMMENT ON COLUMN tramites.procedure_instance_message_revisions.previous_body IS
    '@pii:low Texto previo del mensaje conservado para «ver original».';

ALTER TABLE tramites.procedure_instance_message_revisions ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_message_revisions;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_message_revisions
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

DROP TRIGGER IF EXISTS tr_pi_msg_revisions_row_version ON tramites.procedure_instance_message_revisions;
CREATE TRIGGER tr_pi_msg_revisions_row_version
    BEFORE UPDATE ON tramites.procedure_instance_message_revisions
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_pi_msg_revisions_audit ON tramites.procedure_instance_message_revisions;
CREATE TRIGGER tr_pi_msg_revisions_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_instance_message_revisions
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

CREATE TABLE IF NOT EXISTS tramites.procedure_message_email_dispatches (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_procedure_message_email_dispatches PRIMARY KEY (id),

    tenant_id uuid NOT NULL
        CONSTRAINT fk_pm_email_dispatches_tenant
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    message_id uuid NOT NULL
        CONSTRAINT fk_pm_email_dispatches_message
        REFERENCES tramites.procedure_instance_messages (id) ON DELETE CASCADE ON UPDATE CASCADE,

    procedure_instance_id uuid NOT NULL
        CONSTRAINT fk_pm_email_dispatches_procedure_instance
        REFERENCES tramites.procedure_instances (id) ON DELETE CASCADE ON UPDATE CASCADE,

    recipient_side varchar(16) NOT NULL,
    recipients jsonb NOT NULL DEFAULT '[]'::jsonb,
    status varchar(16) NOT NULL,
    failure_reason varchar(80) NULL,
    attempts integer NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NULL,
    lease_until timestamptz NULL,
    dispatched_at timestamptz NULL,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid NULL,
    updated_at timestamptz NULL,
    updated_by uuid NULL,
    deleted_at timestamptz NULL,
    deleted_by uuid NULL,

    CONSTRAINT ck_pm_email_dispatches_recipient_side CHECK (recipient_side IN ('SUPER_ADMIN', 'OT')),
    CONSTRAINT ck_pm_email_dispatches_recipients_array CHECK (jsonb_typeof(recipients) = 'array'),
    CONSTRAINT ck_pm_email_dispatches_status CHECK (status IN ('pendiente', 'encolado', 'enviado', 'fallido', 'omitido')),
    CONSTRAINT ck_pm_email_dispatches_attempts CHECK (attempts >= 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_pm_email_dispatches_message
    ON tramites.procedure_message_email_dispatches (message_id);

CREATE INDEX IF NOT EXISTS ix_pm_email_dispatches_tenant_instance
    ON tramites.procedure_message_email_dispatches (tenant_id, procedure_instance_id, created_at DESC);

CREATE INDEX IF NOT EXISTS ix_pm_email_dispatches_pending
    ON tramites.procedure_message_email_dispatches (next_attempt_at, created_at)
    WHERE status IN ('pendiente', 'fallido') AND deleted_at IS NULL;

COMMENT ON TABLE tramites.procedure_message_email_dispatches IS
    'Épica #14775 — cola/outbox de avisos por correo de mensajes publicados (reintento en segundo plano sin duplicar y registro de omitido).';
COMMENT ON COLUMN tramites.procedure_message_email_dispatches.recipients IS
    '@pii:medium Lista JSON de destinatarios resueltos al publicar el mensaje.';
COMMENT ON COLUMN tramites.procedure_message_email_dispatches.status IS
    'Estado del aviso: pendiente | encolado | enviado | fallido | omitido (sin destinatario configurado).';

ALTER TABLE tramites.procedure_message_email_dispatches ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_message_email_dispatches;
CREATE POLICY tenant_isolation ON tramites.procedure_message_email_dispatches
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

DROP TRIGGER IF EXISTS tr_pm_email_dispatches_row_version ON tramites.procedure_message_email_dispatches;
CREATE TRIGGER tr_pm_email_dispatches_row_version
    BEFORE UPDATE ON tramites.procedure_message_email_dispatches
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_pm_email_dispatches_audit ON tramites.procedure_message_email_dispatches;
CREATE TRIGGER tr_pm_email_dispatches_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.procedure_message_email_dispatches
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();
