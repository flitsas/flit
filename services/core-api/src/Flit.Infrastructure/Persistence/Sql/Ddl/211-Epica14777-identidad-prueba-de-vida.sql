-- =============================================================================
-- Épica #14777 — prueba de vida de la captura manual (dos giros de cabeza, derecha e izquierda).
-- Migración EF: 20261201140000_Epica14777_IdentidadPruebaDeVida. Aditiva, idempotente y reversible (Down en la migración).
--
-- Dos fotos de evidencia (una por giro) guardadas con la validación y el resultado INFORMATIVO de la prueba (mismo criterio que
-- el DDL 171 / HU #14310: no es un control de seguridad y nunca bloquea la captura). Columnas simples con CHECK de lista cerrada.
-- NULL = captura anterior a este cambio o sin fotos de vida. La RLS y el trigger de auditoría ya cubren las columnas.
-- =============================================================================

ALTER TABLE tramites.procedure_instance_biometric_validations
    ADD COLUMN IF NOT EXISTS life_right_photo_path varchar(1000) NULL,
    ADD COLUMN IF NOT EXISTS life_left_photo_path varchar(1000) NULL,
    ADD COLUMN IF NOT EXISTS life_check_status varchar(20) NULL,
    ADD COLUMN IF NOT EXISTS life_check_reason varchar(30) NULL;

ALTER TABLE tramites.procedure_instance_biometric_validations
    DROP CONSTRAINT IF EXISTS ck_biometric_validations_life_check;

ALTER TABLE tramites.procedure_instance_biometric_validations
    ADD CONSTRAINT ck_biometric_validations_life_check CHECK (
        (life_check_status IS NULL OR life_check_status IN ('verificada', 'no_verificada'))
        AND (life_check_reason IS NULL OR life_check_reason IN ('giro_no_detectado', 'sin_soporte', 'sin_resultado'))
        -- el motivo solo existe en una prueba no verificada (COALESCE: un estado NULL no deja pasar un motivo)
        AND (life_check_reason IS NULL OR COALESCE(life_check_status, '') = 'no_verificada')
    );

COMMENT ON COLUMN tramites.procedure_instance_biometric_validations.life_check_status IS
    'Épica #14777: resultado informativo de la prueba de vida en el dispositivo (verificada|no_verificada). NULL = captura anterior.';
