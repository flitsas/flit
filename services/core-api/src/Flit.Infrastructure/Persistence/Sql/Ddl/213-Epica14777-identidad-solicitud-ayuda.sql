-- =============================================================================
-- Épica #14777 (FLIT - EVOLUTION) — «Ajustes al proceso de validación de identidad»: solicitud de ayuda del cliente en la
-- captura manual. Migración EF: 20261211100000_Epica14777_IdentidadSolicitudAyuda. Idempotente y aditiva.
--
--   tramites.identity_help_requests          UNA cabecera por validación de identidad (UNIQUE validation_id): ticket de soporte
--                                            (Bug en ADO) y estado de despacho de cada canal (correo, ticket).
--   tramites.identity_help_request_entries   UN detalle por cada envío del cliente (novedad, paso, fecha, IP). Cada fila lleva su
--                                            propio estado de despacho por canal: así un fallo de un canal nunca bloquea al otro y
--                                            nunca se pierde una solicitud (se reintenta con backoff).
--
-- La solicitud la crea el cliente desde un enlace PÚBLICO (sin sesión): la fila toma el tenant de la validación. NO guarda el
-- documento, imágenes ni el token; el nombre y el correo del cliente se leen de la validación al despachar (no se duplican).
-- RLS decorativa (convención vigente: sin FORCE ROW LEVEL SECURITY y la app conecta como owner), con cláusula de SuperAdmin.
-- =============================================================================

CREATE TABLE IF NOT EXISTS tramites.identity_help_requests (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_identity_help_requests PRIMARY KEY (id),

    tenant_id uuid NOT NULL
        CONSTRAINT fk_identity_help_requests_tenant
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    validation_id uuid NOT NULL
        CONSTRAINT fk_identity_help_requests_validation
        REFERENCES tramites.procedure_instance_biometric_validations (id) ON DELETE CASCADE ON UPDATE CASCADE,

    procedure_instance_id uuid NULL
        CONSTRAINT fk_identity_help_requests_procedure_instance
        REFERENCES tramites.procedure_instances (id) ON DELETE CASCADE ON UPDATE CASCADE,

    -- Id del work item (Bug) en el proyecto de soporte. NULL hasta que el primer despacho lo crea.
    ticket_id integer NULL,
    ticket_created_at timestamptz NULL,

    -- Estado resumen por canal: pendiente | enviado/creado | fallido (el último intento falló; se sigue reintentando).
    email_status varchar(12) NOT NULL DEFAULT 'pendiente',
    email_attempts integer NOT NULL DEFAULT 0,
    email_last_error varchar(60) NULL,
    ticket_status varchar(12) NOT NULL DEFAULT 'pendiente',
    ticket_attempts integer NOT NULL DEFAULT 0,
    ticket_last_error varchar(60) NULL,

    -- Arrendamiento del despacho: evita que dos réplicas procesen la misma cabecera a la vez.
    lease_until timestamptz NULL,

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NULL,

    CONSTRAINT ck_identity_help_requests_email_status CHECK (email_status IN ('pendiente', 'enviado', 'fallido')),
    CONSTRAINT ck_identity_help_requests_ticket_status CHECK (ticket_status IN ('pendiente', 'creado', 'fallido'))
);

-- Una cabecera por validación: es lo que decide «reenvío» y hace idempotente la creación concurrente.
CREATE UNIQUE INDEX IF NOT EXISTS uq_identity_help_requests_validation
    ON tramites.identity_help_requests (validation_id);
CREATE INDEX IF NOT EXISTS ix_identity_help_requests_tenant
    ON tramites.identity_help_requests (tenant_id);
CREATE INDEX IF NOT EXISTS ix_identity_help_requests_procedure_instance
    ON tramites.identity_help_requests (procedure_instance_id) WHERE procedure_instance_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS tramites.identity_help_request_entries (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_identity_help_request_entries PRIMARY KEY (id),

    tenant_id uuid NOT NULL
        CONSTRAINT fk_identity_help_request_entries_tenant
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE CASCADE,

    request_id uuid NOT NULL
        CONSTRAINT fk_identity_help_request_entries_request
        REFERENCES tramites.identity_help_requests (id) ON DELETE CASCADE ON UPDATE CASCADE,

    -- Texto libre del cliente (máx. 1000, saneado). NUNCA documento ni token.
    novedad varchar(1000) NOT NULL,
    -- datos | rostro | anverso | reverso | firma | enviando | terminal (NULL = no informado).
    paso varchar(20) NULL,
    ip text NULL,
    created_at timestamptz NOT NULL DEFAULT now(),

    -- Despacho por canal, independiente: *_at NULL = pendiente.
    email_sent_at timestamptz NULL,
    email_attempts integer NOT NULL DEFAULT 0,
    email_next_attempt_at timestamptz NULL,
    ticket_synced_at timestamptz NULL,
    ticket_attempts integer NOT NULL DEFAULT 0,
    ticket_next_attempt_at timestamptz NULL,

    CONSTRAINT ck_identity_help_request_entries_paso
        CHECK (paso IS NULL OR paso IN ('datos', 'rostro', 'anverso', 'reverso', 'firma', 'enviando', 'terminal')),
    CONSTRAINT ck_identity_help_request_entries_novedad CHECK (length(btrim(novedad)) > 0)
);

CREATE INDEX IF NOT EXISTS ix_identity_help_request_entries_request
    ON tramites.identity_help_request_entries (request_id, created_at);
-- Sirve la cola del despacho: solo las filas con algún canal pendiente.
CREATE INDEX IF NOT EXISTS ix_identity_help_request_entries_pending
    ON tramites.identity_help_request_entries (request_id)
    WHERE email_sent_at IS NULL OR ticket_synced_at IS NULL;

COMMENT ON TABLE tramites.identity_help_requests IS
    'Épica #14777 — cabecera de la solicitud de ayuda del cliente en la captura manual de identidad: una por validación. Guarda el ticket (Bug en ADO) y el estado de despacho por canal. Sin PII.';
COMMENT ON COLUMN tramites.identity_help_requests.ticket_id IS
    'Work item (Bug) del proyecto de soporte. NULL hasta que el despacho lo crea; los reenvíos posteriores se comentan en el mismo.';
COMMENT ON COLUMN tramites.identity_help_requests.email_status IS 'pendiente | enviado | fallido (último intento fallido; se reintenta).';
COMMENT ON COLUMN tramites.identity_help_requests.ticket_status IS 'pendiente | creado | fallido (último intento fallido; se reintenta).';
COMMENT ON COLUMN tramites.identity_help_requests.lease_until IS 'Arrendamiento del despacho entre réplicas; vence solo.';
COMMENT ON TABLE tramites.identity_help_request_entries IS
    'Épica #14777 — un envío del cliente (novedad + paso + IP) y su estado de despacho por canal (correo a soporte, ticket).';
COMMENT ON COLUMN tramites.identity_help_request_entries.novedad IS '@pii:low Texto libre del cliente, máx. 1000. Nunca documento ni token.';
COMMENT ON COLUMN tramites.identity_help_request_entries.ip IS '@pii:medium IP desde la que el cliente envió la solicitud.';
COMMENT ON COLUMN tramites.identity_help_request_entries.email_sent_at IS 'NULL = correo a soporte pendiente.';
COMMENT ON COLUMN tramites.identity_help_request_entries.ticket_synced_at IS 'NULL = pendiente de reflejarse en el ticket (creación o comentario).';

-- RLS (decorativa, como el resto del schema tramites) + auditoría + versión de fila.
ALTER TABLE tramites.identity_help_requests ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.identity_help_requests;
CREATE POLICY tenant_isolation ON tramites.identity_help_requests
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

ALTER TABLE tramites.identity_help_request_entries ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.identity_help_request_entries;
CREATE POLICY tenant_isolation ON tramites.identity_help_request_entries
    USING (
        current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

DROP TRIGGER IF EXISTS tr_identity_help_requests_row_version ON tramites.identity_help_requests;
CREATE TRIGGER tr_identity_help_requests_row_version BEFORE UPDATE ON tramites.identity_help_requests
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_identity_help_requests_audit ON tramites.identity_help_requests;
CREATE TRIGGER tr_identity_help_requests_audit AFTER INSERT OR UPDATE OR DELETE ON tramites.identity_help_requests
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

DROP TRIGGER IF EXISTS tr_identity_help_request_entries_audit ON tramites.identity_help_request_entries;
CREATE TRIGGER tr_identity_help_request_entries_audit AFTER INSERT OR UPDATE OR DELETE ON tramites.identity_help_request_entries
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();
