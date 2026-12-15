-- HU #14996 (Feature #14995, épica #14676) — schema del lote de carga masiva de documentos entre trámites.
-- Migración: Epica14676_CargaDocumentosLotes · ADR-0100 (Propuesto) · diseño técnico §6.2.
--
-- Cinco tablas en tramites (NO toca tramites.procedure_instance_attachments ni ninguna tabla existente):
--   carga_documentos_settings        parámetros del motor, fila única global (sin tenant_id, sin RLS)
--   carga_documentos_batches         cabecera del lote (una compañía, un principal, un canal)
--   carga_documentos_batch_tramites  conjunto congelado de trámites del lote
--   carga_documentos_files           archivos (temporales) y su análisis/decisión
--   carga_documentos_audit           traza append-only (Ley 1581)
--
-- RLS DECORATIVA (convención vigente, patrón DDL 133): sin FORCE ROW LEVEL SECURITY y la app conecta como owner.
-- El aislamiento real es de aplicación: tenant_id del JWT + dueño del lote por requested_by_user_id = sub.
--
-- EXCEPCIONES (ADR-0100, patrón ADR-0070):
--   E1 settings global sin tenant_id/RLS/soft delete (precedente DDL 133, 207).
--   E2 sin soft delete (deleted_*) en las tablas del lote: datos temporales; su ciclo de vida es status + purga
--      (purged_at, storage_path NULL) y la retención la fija retention_hours.
--   E4 índices sin tenant_id a la cabeza: lote activo por principal, reclamo del worker y purga entre tenants.
--   E6 sin trg_audit_log en batches (dek_wrapped) ni en files (ocr_data lleva datos de personas); la traza es
--      tramites.carga_documentos_audit.
--
-- Idempotente y sin BEGIN/COMMIT: lo ejecuta la migración EF dentro de su transacción.

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 1. tramites.carga_documentos_settings — fila única global
-- ════════════════════════════════════════════════════════════════════════════════════════════════
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_settings (
    id                     uuid        NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_settings PRIMARY KEY (id),
    max_tramites_per_batch integer     NOT NULL DEFAULT 100
        CONSTRAINT ck_cd_settings_max_tramites CHECK (max_tramites_per_batch BETWEEN 1 AND 100),
    max_files_per_batch    integer     NOT NULL DEFAULT 600
        CONSTRAINT ck_cd_settings_max_files CHECK (max_files_per_batch BETWEEN 1 AND 2000),
    max_total_mb           integer     NOT NULL DEFAULT 600
        CONSTRAINT ck_cd_settings_total CHECK (max_total_mb BETWEEN 1 AND 4096),
    item_slots             smallint    NOT NULL DEFAULT 2
        CONSTRAINT ck_cd_settings_slots CHECK (item_slots BETWEEN 1 AND 6),
    item_timeout_seconds   integer     NOT NULL DEFAULT 180
        CONSTRAINT ck_cd_settings_timeout CHECK (item_timeout_seconds BETWEEN 1 AND 3600),
    item_lease_seconds     integer     NOT NULL DEFAULT 420,
    max_item_attempts      smallint    NOT NULL DEFAULT 2
        CONSTRAINT ck_cd_settings_attempts CHECK (max_item_attempts BETWEEN 1 AND 5),
    retention_hours        integer     NOT NULL DEFAULT 24
        CONSTRAINT ck_cd_settings_retention CHECK (retention_hours BETWEEN 1 AND 72),
    inactivity_expiry_days integer     NOT NULL DEFAULT 7
        CONSTRAINT ck_cd_settings_inactivity CHECK (inactivity_expiry_days BETWEEN 1 AND 30),
    created_at             timestamptz NOT NULL DEFAULT now(),
    updated_at             timestamptz NULL,
    updated_by             uuid        NULL,
    row_version            bigint      NOT NULL DEFAULT 0,
    -- Una ejecución nunca sobrevive a su propio lease; el lease tiene tope.
    CONSTRAINT ck_cd_settings_lease CHECK (item_lease_seconds > item_timeout_seconds AND item_lease_seconds <= 3600)
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_carga_documentos_settings_singleton
    ON tramites.carga_documentos_settings ((true));

DROP TRIGGER IF EXISTS tr_carga_documentos_settings_row_version ON tramites.carga_documentos_settings;
CREATE TRIGGER tr_carga_documentos_settings_row_version
    BEFORE UPDATE ON tramites.carga_documentos_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_carga_documentos_settings_audit ON tramites.carga_documentos_settings;
CREATE TRIGGER tr_carga_documentos_settings_audit
    AFTER INSERT OR UPDATE OR DELETE ON tramites.carga_documentos_settings
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

-- Sembrado reproducible: no duplica ni pisa valores ya calibrados.
INSERT INTO tramites.carga_documentos_settings (id)
SELECT uuidv7()
 WHERE NOT EXISTS (SELECT 1 FROM tramites.carga_documentos_settings);

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 2. tramites.carga_documentos_batches — cabecera del lote
-- ════════════════════════════════════════════════════════════════════════════════════════════════
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_batches (
    id                    uuid        NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_batches PRIMARY KEY (id),
    tenant_id             uuid        NOT NULL,
    requested_by_user_id  uuid        NULL,   -- NULL cuando el principal no es un usuario (integración, buzón)
    requested_role_code   text        NULL,
    -- Extensibilidad por canal (ADR-0100). Hoy solo channel = 'tramites' y principal_type = 'usuario' están activos.
    -- Mismos valores que ck_procedure_instances_channel (DDL 172, HU #14317).
    channel               text        NOT NULL DEFAULT 'tramites'
        CONSTRAINT ck_cd_batches_channel CHECK (channel IN ('tramites', 'pn_web', 'pn_punto', 'integracion', 'aplicacion')),
    principal_type        text        NOT NULL DEFAULT 'usuario'
        CONSTRAINT ck_cd_batches_principal_type CHECK (principal_type IN ('usuario', 'integracion_ict', 'buzon_correo', 'formulario')),
    principal_key         uuid        NOT NULL, -- id del usuario, de la integración o del buzón: base de «1 lote activo por principal»
    confirmation_mode     text        NOT NULL DEFAULT 'manual'
        CONSTRAINT ck_cd_batches_confirmation_mode CHECK (confirmation_mode IN ('manual', 'automatica_por_regla')),
    idempotency_key       text        NULL
        CONSTRAINT ck_cd_batches_idem_len CHECK (idempotency_key IS NULL OR length(idempotency_key) BETWEEN 1 AND 100),
    request_hash          text        NULL,   -- huella del contenido: distingue repetición de conflicto
    result_notified_at    timestamptz NULL,   -- punto de extensión: resultado ya notificado (webhook/evento futuro)
    origin                text        NOT NULL
        CONSTRAINT ck_cd_batches_origin CHECK (origin IN ('por_tramite', 'zip')),
    status                text        NOT NULL DEFAULT 'subiendo'
        CONSTRAINT ck_cd_batches_status CHECK (status IN
            ('subiendo', 'en_cola', 'analizando', 'listo_revision', 'confirmando',
             'completado', 'completado_parcial', 'fallido', 'cancelado', 'expirado')),
    ocr_applied           boolean     NOT NULL DEFAULT false, -- valor del interruptor de OCR al crear el lote
    total_tramites        integer     NOT NULL
        CONSTRAINT ck_cd_batches_total CHECK (total_tramites BETWEEN 1 AND 100),
    files_count           integer     NOT NULL DEFAULT 0,
    analyzed_count        integer     NOT NULL DEFAULT 0,
    error_count           integer     NOT NULL DEFAULT 0,
    confirmed_count       integer     NOT NULL DEFAULT 0,
    dek_wrapped           bytea       NULL,
    last_activity_at      timestamptz NOT NULL DEFAULT now(), -- base de la expiración por inactividad (7 días)
    last_claimed_at       timestamptz NULL,
    started_at            timestamptz NULL,
    ready_at              timestamptz NULL,
    confirmed_at          timestamptz NULL,
    finished_at           timestamptz NULL,
    expires_at            timestamptz NULL,
    purged_at             timestamptz NULL,
    error_code            text        NULL,
    created_at            timestamptz NOT NULL DEFAULT now(),
    created_by            uuid        NOT NULL,
    updated_at            timestamptz NULL,
    updated_by            uuid        NULL,
    row_version           bigint      NOT NULL DEFAULT 0,

    CONSTRAINT fk_cd_batches_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_batches_users FOREIGN KEY (requested_by_user_id)
        REFERENCES identity.users (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT ck_cd_batches_user_principal CHECK (principal_type <> 'usuario' OR requested_by_user_id IS NOT NULL),
    CONSTRAINT ck_cd_batches_counts CHECK (
        files_count >= 0 AND analyzed_count >= 0 AND error_count >= 0 AND confirmed_count >= 0),
    -- Activo ⇒ DEK viva; purga = DEK destruida.
    CONSTRAINT ck_cd_batches_dek_active CHECK (
        status IN ('completado', 'completado_parcial', 'fallido', 'cancelado', 'expirado') OR dek_wrapped IS NOT NULL),
    CONSTRAINT ck_cd_batches_purged CHECK (purged_at IS NULL OR dek_wrapped IS NULL)
);

-- 1 lote activo por principal (409 lote_activo con el id del activo). E4: por principal, transversal a compañías.
CREATE UNIQUE INDEX IF NOT EXISTS uq_cd_batches_active_per_principal
    ON tramites.carga_documentos_batches (principal_key)
    WHERE status IN ('subiendo', 'en_cola', 'analizando', 'listo_revision', 'confirmando');
-- Idempotencia por envío: única por compañía y canal (misma clave en otro tenant o canal = otro lote).
CREATE UNIQUE INDEX IF NOT EXISTS uq_cd_batches_idempotency
    ON tramites.carga_documentos_batches (tenant_id, channel, idempotency_key)
    WHERE idempotency_key IS NOT NULL;
-- «Mis lotes» / lote del usuario por estado (también cubre la FK de tenant).
CREATE INDEX IF NOT EXISTS ix_cd_batches_tenant_user_status
    ON tramites.carga_documentos_batches (tenant_id, requested_by_user_id, status);
CREATE INDEX IF NOT EXISTS ix_cd_batches_channel
    ON tramites.carga_documentos_batches (tenant_id, channel, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_cd_batches_tenant_created
    ON tramites.carga_documentos_batches (tenant_id, created_at DESC);
-- FK de usuario (columna opcional).
CREATE INDEX IF NOT EXISTS ix_cd_batches_user
    ON tramites.carga_documentos_batches (requested_by_user_id) WHERE requested_by_user_id IS NOT NULL;
-- E4: cola del worker entre tenants (round-robin), parcial y pequeño.
CREATE INDEX IF NOT EXISTS ix_cd_batches_claim
    ON tramites.carga_documentos_batches (last_claimed_at NULLS FIRST, created_at)
    WHERE status IN ('en_cola', 'analizando', 'confirmando');
-- E4: purga entre tenants por expiración.
CREATE INDEX IF NOT EXISTS ix_cd_batches_purge
    ON tramites.carga_documentos_batches (expires_at) WHERE purged_at IS NULL AND expires_at IS NOT NULL;
-- E4: expiración por inactividad de lotes no terminales.
CREATE INDEX IF NOT EXISTS ix_cd_batches_inactivity
    ON tramites.carga_documentos_batches (last_activity_at)
    WHERE status IN ('subiendo', 'en_cola', 'analizando', 'listo_revision') AND purged_at IS NULL;

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 3. tramites.carga_documentos_batch_tramites — conjunto congelado y ya validado por visibilidad
-- ════════════════════════════════════════════════════════════════════════════════════════════════
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_batch_tramites (
    id                    uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_batch_tramites PRIMARY KEY (id),
    tenant_id             uuid NOT NULL,
    batch_id              uuid NOT NULL,
    procedure_instance_id uuid NOT NULL,
    tramite_code          text NOT NULL,
    plate                 text NULL,
    procedure_id          text NOT NULL,
    vin                   text NULL,          -- para el cruce de VIN en la revisión
    requested_reference   text NULL,          -- ID o placa con que el canal identificó el trámite (NULL si vino por selección)
    created_at            timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_cd_bt_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_bt_batches FOREIGN KEY (batch_id)
        REFERENCES tramites.carga_documentos_batches (id) ON DELETE CASCADE ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_bt_instances FOREIGN KEY (procedure_instance_id)
        REFERENCES tramites.procedure_instances (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT uq_cd_bt_batch_instance UNIQUE (batch_id, procedure_instance_id)
);
CREATE INDEX IF NOT EXISTS ix_cd_bt_tenant_batch ON tramites.carga_documentos_batch_tramites (tenant_id, batch_id);
CREATE INDEX IF NOT EXISTS ix_cd_bt_instance ON tramites.carga_documentos_batch_tramites (procedure_instance_id);

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 4. tramites.carga_documentos_files — archivos del lote (temporales)
-- ════════════════════════════════════════════════════════════════════════════════════════════════
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_files (
    id                    uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_files PRIMARY KEY (id),
    tenant_id             uuid NOT NULL,
    batch_id              uuid NOT NULL,
    parent_file_id        uuid NULL,          -- entrada de un zip → archivo zip padre
    target_instance_id    uuid NULL,          -- trámite destino; NULL = sin asignar
    original_name         text NOT NULL,
    folder_code           text NULL,
    mimetype              text NOT NULL,
    size_bytes            bigint NOT NULL CONSTRAINT ck_cd_files_size CHECK (size_bytes > 0),
    sha256                text NOT NULL,
    storage_path          text NULL,          -- ubicación temporal; NULL tras la purga
    is_zip                boolean NOT NULL DEFAULT false,
    analysis_status       text NOT NULL DEFAULT 'pendiente'
        CONSTRAINT ck_cd_files_analysis CHECK (analysis_status IN ('pendiente', 'analizando', 'analizado', 'error')),
    attempts              smallint NOT NULL DEFAULT 0,
    lease_until           timestamptz NULL,
    proposed_doc_tipo     text NULL,          -- tipo propuesto
    doc_tipo_source       text NULL
        CONSTRAINT ck_cd_files_source CHECK (doc_tipo_source IS NULL OR doc_tipo_source IN ('nombre', 'ocr', 'manual')),
    ocr_state             text NOT NULL DEFAULT 'sin_prompt'
        CONSTRAINT ck_cd_files_ocr_state CHECK (ocr_state IN ('ok', 'no_disponible', 'omitido_interruptor', 'sin_prompt')),
    ocr_ok                boolean NULL,       -- veredicto OCR (VIN/placa)
    ocr_data              jsonb NULL,
    ocr_message           text NULL,
    error_code            text NULL,          -- motivo del error / rechazo
    decision_include      boolean NULL,
    decision_doc_tipo     text NULL,
    decision_instance_id  uuid NULL,
    decision_replace      boolean NOT NULL DEFAULT false,
    confirm_status        text NOT NULL DEFAULT 'pendiente'
        CONSTRAINT ck_cd_files_confirm CHECK (confirm_status IN ('pendiente', 'adjuntado', 'omitido', 'fallido', 'descartado')),
    confirm_reason_code   text NULL,
    attachment_id         uuid NULL,          -- adjunto definitivo creado al confirmar (sin FK: el lote no depende de él)
    created_at            timestamptz NOT NULL DEFAULT now(),
    updated_at            timestamptz NULL,
    row_version           bigint NOT NULL DEFAULT 0,
    CONSTRAINT fk_cd_files_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_files_batches FOREIGN KEY (batch_id)
        REFERENCES tramites.carga_documentos_batches (id) ON DELETE CASCADE ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_files_parent FOREIGN KEY (parent_file_id)
        REFERENCES tramites.carga_documentos_files (id) ON DELETE CASCADE ON UPDATE RESTRICT,
    CONSTRAINT fk_cd_files_target FOREIGN KEY (target_instance_id)
        REFERENCES tramites.procedure_instances (id) ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX IF NOT EXISTS ix_cd_files_tenant_batch ON tramites.carga_documentos_files (tenant_id, batch_id);
CREATE INDEX IF NOT EXISTS ix_cd_files_batch ON tramites.carga_documentos_files (batch_id);
CREATE INDEX IF NOT EXISTS ix_cd_files_parent ON tramites.carga_documentos_files (parent_file_id) WHERE parent_file_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_cd_files_target ON tramites.carga_documentos_files (target_instance_id) WHERE target_instance_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_cd_files_claim
    ON tramites.carga_documentos_files (batch_id, analysis_status, lease_until)
    WHERE analysis_status IN ('pendiente', 'analizando');

DROP TRIGGER IF EXISTS tr_carga_documentos_files_row_version ON tramites.carga_documentos_files;
CREATE TRIGGER tr_carga_documentos_files_row_version
    BEFORE UPDATE ON tramites.carga_documentos_files
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_carga_documentos_batches_row_version ON tramites.carga_documentos_batches;
CREATE TRIGGER tr_carga_documentos_batches_row_version
    BEFORE UPDATE ON tramites.carga_documentos_batches
    FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 5. tramites.carga_documentos_audit — append-only (Ley 1581)
-- ════════════════════════════════════════════════════════════════════════════════════════════════
CREATE TABLE IF NOT EXISTS tramites.carga_documentos_audit (
    id            uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_audit PRIMARY KEY (id),
    tenant_id     uuid NOT NULL,
    batch_id      uuid NOT NULL,
    event         text NOT NULL
        CONSTRAINT ck_cd_audit_event CHECK (event IN
            ('lote_creado', 'analisis_listo', 'lote_confirmado', 'lote_finalizado', 'lote_cancelado',
             'lote_purgado', 'interruptor_ocr_apagado', 'idempotencia_repetida')),
    actor_user_id uuid NULL,
    detail        jsonb NULL,
    created_at    timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_cd_audit_tenants FOREIGN KEY (tenant_id)
        REFERENCES identity.tenants (id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    -- La traza sobrevive: un lote no se borra físicamente mientras tenga auditoría.
    CONSTRAINT fk_cd_audit_batches FOREIGN KEY (batch_id)
        REFERENCES tramites.carga_documentos_batches (id) ON DELETE RESTRICT ON UPDATE RESTRICT
);
CREATE INDEX IF NOT EXISTS ix_cd_audit_tenant_batch ON tramites.carga_documentos_audit (tenant_id, batch_id, created_at);
CREATE INDEX IF NOT EXISTS ix_cd_audit_batch ON tramites.carga_documentos_audit (batch_id);

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 6. RLS (decorativa, patrón DDL 133) en las 4 tablas con tenant_id
-- ════════════════════════════════════════════════════════════════════════════════════════════════
ALTER TABLE tramites.carga_documentos_batches ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.carga_documentos_batches;
CREATE POLICY tenant_isolation ON tramites.carga_documentos_batches
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.carga_documentos_batch_tramites ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.carga_documentos_batch_tramites;
CREATE POLICY tenant_isolation ON tramites.carga_documentos_batch_tramites
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.carga_documentos_files ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.carga_documentos_files;
CREATE POLICY tenant_isolation ON tramites.carga_documentos_files
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

ALTER TABLE tramites.carga_documentos_audit ENABLE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON tramites.carga_documentos_audit;
CREATE POLICY tenant_isolation ON tramites.carga_documentos_audit
    USING (current_setting('app.is_superadmin', true) = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid);

-- ════════════════════════════════════════════════════════════════════════════════════════════════
-- 7. Comentarios (incluye PII)
-- ════════════════════════════════════════════════════════════════════════════════════════════════
COMMENT ON TABLE tramites.carga_documentos_settings IS
    'HU #14996 (Feature #14995, ADR-0100) — parámetros del motor de carga masiva de documentos. Fila única (uq_carga_documentos_settings_singleton). GLOBAL DE PLATAFORMA: sin tenant_id ni RLS.';
COMMENT ON COLUMN tramites.carga_documentos_settings.inactivity_expiry_days IS 'Días sin actividad tras los cuales un lote no confirmado expira y se purga (7 por defecto, HU 2.4).';
COMMENT ON COLUMN tramites.carga_documentos_settings.item_lease_seconds IS 'Lease del reclamo de archivo; siempre > item_timeout_seconds y <= 3600 s.';

COMMENT ON TABLE tramites.carga_documentos_batches IS
    'HU #14996 (Feature #14995, ADR-0100) — cabecera de un lote de carga masiva de documentos entre trámites. Una compañía, un principal, un canal. Máximo un lote activo por principal (uq_cd_batches_active_per_principal). RLS decorativa: el aislamiento es por requested_by_user_id = sub en el repositorio.';
COMMENT ON COLUMN tramites.carga_documentos_batches.channel IS 'Canal/origen del lote; mismo catálogo que procedure_instances.channel (DDL 172, #14317). Hoy solo tramites.';
COMMENT ON COLUMN tramites.carga_documentos_batches.principal_type IS 'Tipo de solicitante: usuario (hoy), integracion_ict, buzon_correo, formulario (futuros).';
COMMENT ON COLUMN tramites.carga_documentos_batches.principal_key IS 'Id del usuario/integración/buzón; base del «un lote activo por principal».';
COMMENT ON COLUMN tramites.carga_documentos_batches.requested_by_user_id IS '@pii:low — usuario solicitante (dueño del lote).';
COMMENT ON COLUMN tramites.carga_documentos_batches.origin IS 'Modo de carga: por_tramite (archivos asignados por fila) o zip (plantilla con carpetas ID_placa/).';
COMMENT ON COLUMN tramites.carga_documentos_batches.confirmation_mode IS 'manual (hoy) o automatica_por_regla (futuro).';
COMMENT ON COLUMN tramites.carga_documentos_batches.idempotency_key IS 'Clave de idempotencia del envío; única por (tenant_id, channel).';
COMMENT ON COLUMN tramites.carga_documentos_batches.request_hash IS 'Huella del contenido para distinguir repetición idempotente de conflicto.';
COMMENT ON COLUMN tramites.carga_documentos_batches.result_notified_at IS 'Punto de extensión: instante en que el resultado se notificó al canal (webhook/evento futuro).';
COMMENT ON COLUMN tramites.carga_documentos_batches.ocr_applied IS 'Valor del interruptor de OCR al crear el lote (F4); no cambia después.';
COMMENT ON COLUMN tramites.carga_documentos_batches.last_activity_at IS 'Última actividad del usuario sobre el lote; base de la expiración a los 7 días sin actividad.';
COMMENT ON COLUMN tramites.carga_documentos_batches.dek_wrapped IS 'Clave de datos del lote envuelta con Data Protection. NULL tras la purga/cancelación = borrado criptográfico. Nunca sale a audit.audit_logs: sin trg_audit_log (E6).';
COMMENT ON COLUMN tramites.carga_documentos_batches.expires_at IS 'Fecha tras la cual los temporales se purgan.';

COMMENT ON TABLE tramites.carga_documentos_batch_tramites IS
    'HU #14996 — conjunto congelado de trámites del lote, ya validado por visibilidad. El cruce del zip y los destinos se resuelven contra este conjunto, nunca contra procedure_instances.';
COMMENT ON COLUMN tramites.carga_documentos_batch_tramites.plate IS '@pii:low — placa del trámite.';
COMMENT ON COLUMN tramites.carga_documentos_batch_tramites.vin IS '@pii:low — VIN para el cruce en la revisión.';
COMMENT ON COLUMN tramites.carga_documentos_batch_tramites.requested_reference IS '@pii:low — ID o placa con que el canal identificó el trámite.';

COMMENT ON TABLE tramites.carga_documentos_files IS
    'HU #14996 — archivos temporales del lote, su análisis y su decisión. No toca procedure_instance_attachments hasta confirmar. Sin trg_audit_log (ocr_data lleva datos de personas, E6).';
COMMENT ON COLUMN tramites.carga_documentos_files.original_name IS '@pii:medium — el nombre de archivo puede contener nombres, placas o documentos.';
COMMENT ON COLUMN tramites.carga_documentos_files.storage_path IS 'Ubicación temporal en el almacenamiento (cifrada con la DEK del lote); NULL tras la purga.';
COMMENT ON COLUMN tramites.carga_documentos_files.ocr_data IS '@pii:high — datos extraídos por OCR (personas, identificaciones).';
COMMENT ON COLUMN tramites.carga_documentos_files.ocr_message IS '@pii:medium — mensaje del OCR; puede citar datos del documento.';
COMMENT ON COLUMN tramites.carga_documentos_files.proposed_doc_tipo IS 'Tipo de documento propuesto; fuente en doc_tipo_source (nombre, ocr, manual).';
COMMENT ON COLUMN tramites.carga_documentos_files.ocr_ok IS 'Veredicto OCR (VIN y placa): true coincide, false discrepa, NULL sin veredicto.';
COMMENT ON COLUMN tramites.carga_documentos_files.attachment_id IS 'Adjunto definitivo creado al confirmar; sin FK a propósito (el borrado del lote no debe tocarlo).';

COMMENT ON TABLE tramites.carga_documentos_audit IS
    'HU #14996 — traza append-only del lote (Ley 1581): quién, cuándo, qué trámites, qué se adjuntó. detail no lleva datos personales.';
