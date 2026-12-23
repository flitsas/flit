-- Bug #15224 — evento de identidad por ciclo, reintento persistente y origen del certificado adjunto. Idempotente.

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'tramites' AND table_name = 'identity_validation_outbox' AND column_name = 'next_attempt_at') THEN
        ALTER TABLE tramites.identity_validation_outbox ADD COLUMN next_attempt_at timestamptz;
        -- El tope de intentos pasa de 5 a 8: lo que ya estaba agotado sigue agotado (no se reprocesa solo al desplegar).
        UPDATE tramites.identity_validation_outbox SET attempts = 8 WHERE published_at IS NULL AND attempts >= 5;
    END IF;
END $$;

ALTER TABLE tramites.identity_validation_outbox
  ADD COLUMN IF NOT EXISTS cycle int NOT NULL DEFAULT 1;

DROP INDEX IF EXISTS tramites.uq_identity_validation_outbox_completed;
CREATE UNIQUE INDEX IF NOT EXISTS uq_identity_validation_outbox_completed
  ON tramites.identity_validation_outbox(validation_id, cycle)
  WHERE event_type = 'identity_validation.completed';

ALTER TABLE tramites.procedure_instance_attachments
  ADD COLUMN IF NOT EXISTS source_validation_id uuid;

COMMENT ON COLUMN tramites.identity_validation_outbox.cycle IS 'Bug 15224 — número del resultado de la validación';
COMMENT ON COLUMN tramites.identity_validation_outbox.next_attempt_at IS 'Bug 15224 — no reintentar antes de este instante';
COMMENT ON COLUMN tramites.procedure_instance_attachments.source_validation_id IS 'Bug 15224 — validación de identidad de origen del certificado';
