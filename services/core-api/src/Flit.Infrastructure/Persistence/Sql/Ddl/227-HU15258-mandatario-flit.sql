-- HU #15258 (Épica #15144 Mandatarios) — Mandatario de FLIT: ficha única sin organismo.
-- Migración: 20261228130000_HU15258_MandatarioFlit.
--
-- Qué hace (ADITIVO; los mandatarios existentes quedan con is_flit = false y sin más cambios):
--   1. admin.mandate_signers.is_flit boolean NOT NULL DEFAULT false.
--   2. transit_office_id admite nulo, y SOLO cuando is_flit (ck_mandate_signers_flit_office).
--   3. ck_mandate_signers_flit_model: el de FLIT es persona natural con biometría, con documento y sin firma del baúl.
--   4. uq_mandate_signers_flit_document: una sola ficha de FLIT viva por tipo y número de documento.
-- La validación de identidad no cambia: se resuelve por mandate_signer_id (DDL 129).
-- Las asignaciones a compañías NO van aquí (HU #15263).
-- Idempotente.

ALTER TABLE admin.mandate_signers
    ADD COLUMN IF NOT EXISTS is_flit boolean NOT NULL DEFAULT false;

ALTER TABLE admin.mandate_signers ALTER COLUMN transit_office_id DROP NOT NULL;

DO $mig$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                    WHERE conname = 'ck_mandate_signers_flit_office'
                      AND conrelid = 'admin.mandate_signers'::regclass) THEN
        ALTER TABLE admin.mandate_signers ADD CONSTRAINT ck_mandate_signers_flit_office
            CHECK (is_flit = (transit_office_id IS NULL));
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_constraint
                    WHERE conname = 'ck_mandate_signers_flit_model'
                      AND conrelid = 'admin.mandate_signers'::regclass) THEN
        ALTER TABLE admin.mandate_signers ADD CONSTRAINT ck_mandate_signers_flit_model
            CHECK (NOT is_flit OR (
                signer_model = 'natural'
                AND signature_method IS NOT DISTINCT FROM 'biometria'
                AND signature_vault_id IS NULL
                AND document_number IS NOT NULL));
    END IF;
END
$mig$;

CREATE UNIQUE INDEX IF NOT EXISTS uq_mandate_signers_flit_document
    ON admin.mandate_signers (upper(btrim(document_type)), upper(btrim(document_number)))
    WHERE is_flit AND deleted_at IS NULL;

COMMENT ON COLUMN admin.mandate_signers.is_flit IS
    'HU15258 · Mandatario de FLIT: ficha única de la plataforma, sin organismo de tránsito.';
