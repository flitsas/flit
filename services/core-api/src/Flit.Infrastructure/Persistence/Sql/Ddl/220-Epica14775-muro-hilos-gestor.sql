-- ─────────────────────────────────────────────────────────────────────────────
-- Épica #14775 · F#15070 · HU #15072 (A1) — Muro de mensajes por canal con la
-- empresa gestora. ADR-0102 (Propuesto) sobre ADR-0091.
--
--   tramites.procedure_instance_messages
--     + thread              canal del mensaje, NOT NULL y SIN DEFAULT (SP-1):
--                           organismo-plataforma | gestor-organismo | gestor-plataforma
--     + author_entity_name  entidad visible del autor (organismo o empresa gestora)
--     author_side admite GESTOR; CHECK de coherencia hilo–lado.
--   tramites.procedure_message_email_dispatches
--     recipient_side admite GESTOR; recipients sube a @pii:high (SP-20).
--     Sin columna de hilo: el despacho lo lee de su mensaje (message_id UNIQUE).
--   tramites.procedure_instance_message_revisions: sin cambios (cuelga del mensaje).
--
-- Backfill: todo lo existente queda en organismo-plataforma (los mensajes OT
-- reciben el nombre del organismo como entidad). El backfill dispara
-- tr_pi_messages_row_version y tr_pi_messages_audit sobre las filas que toque.
--
-- IDEMPOTENTE: ADD COLUMN IF NOT EXISTS, UPDATE ... WHERE ... IS NULL,
-- DROP/ADD de los CHECK y CREATE INDEX IF NOT EXISTS.
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE tramites.procedure_instance_messages ADD COLUMN IF NOT EXISTS thread varchar(24) NULL;
ALTER TABLE tramites.procedure_instance_messages ADD COLUMN IF NOT EXISTS author_entity_name varchar(200) NULL;

-- Backfill (G1): lo anterior a esta HU es Organismo ↔ Plataforma; los mensajes OT toman el
-- nombre del organismo como entidad. Una sola sentencia acotada a thread IS NULL: al reaplicar
-- no reescribe ninguna fila que ya tenga hilo (idempotente sin cambios).
UPDATE tramites.procedure_instance_messages m
   SET thread = 'organismo-plataforma',
       author_entity_name = COALESCE(
           m.author_entity_name,
           CASE WHEN m.author_side = 'OT'
                THEN (SELECT o.name FROM catalogs.transit_offices o WHERE o.id = m.transit_office_id)
           END)
 WHERE m.thread IS NULL;

-- SIN DEFAULT (SP-1): un INSERT que olvide el hilo falla con 23502 (fail-closed).
ALTER TABLE tramites.procedure_instance_messages ALTER COLUMN thread SET NOT NULL;

ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_author_side;
ALTER TABLE tramites.procedure_instance_messages ADD  CONSTRAINT ck_pi_messages_author_side
    CHECK (author_side IN ('SUPER_ADMIN', 'OT', 'GESTOR'));

ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_thread;
ALTER TABLE tramites.procedure_instance_messages ADD  CONSTRAINT ck_pi_messages_thread
    CHECK (thread IN ('organismo-plataforma', 'gestor-organismo', 'gestor-plataforma'));

ALTER TABLE tramites.procedure_instance_messages DROP CONSTRAINT IF EXISTS ck_pi_messages_thread_author;
ALTER TABLE tramites.procedure_instance_messages ADD  CONSTRAINT ck_pi_messages_thread_author CHECK (
       (thread = 'organismo-plataforma' AND author_side IN ('SUPER_ADMIN', 'OT'))
    OR (thread = 'gestor-organismo'     AND author_side IN ('GESTOR', 'OT'))
    OR (thread = 'gestor-plataforma'    AND author_side IN ('GESTOR', 'SUPER_ADMIN')));

-- Lectura real del muro: un trámite y un hilo, en orden cronológico estable.
CREATE INDEX IF NOT EXISTS ix_pi_messages_instance_thread_created
    ON tramites.procedure_instance_messages (procedure_instance_id, thread, created_at ASC, id ASC)
    WHERE deleted_at IS NULL;

COMMENT ON TABLE tramites.procedure_instance_messages IS
    'Épica #14775 — mensajes del muro por trámite, por canal (organismo, plataforma, empresa gestora). Finalidad: comunicación operativa del trámite. Nada se borra.';
COMMENT ON COLUMN tramites.procedure_instance_messages.thread IS
    'Épica #14775 / F#15070 — canal del mensaje: organismo-plataforma | gestor-organismo | gestor-plataforma. Sin default: fail-closed.';
COMMENT ON COLUMN tramites.procedure_instance_messages.author_entity_name IS
    '@pii:low Entidad visible del autor al publicar (organismo o empresa gestora). NULL para la plataforma (la UI pone el literal).';

ALTER TABLE tramites.procedure_message_email_dispatches DROP CONSTRAINT IF EXISTS ck_pm_email_dispatches_recipient_side;
ALTER TABLE tramites.procedure_message_email_dispatches ADD  CONSTRAINT ck_pm_email_dispatches_recipient_side
    CHECK (recipient_side IN ('SUPER_ADMIN', 'OT', 'GESTOR'));

COMMENT ON COLUMN tramites.procedure_message_email_dispatches.recipients IS
    '@pii:high Lista JSON de destinatarios resueltos al publicar (incluye correos de personas de la empresa gestora).';
