-- =============================================================================
-- Bug #15020 (FLIT - SOPORTE) — conservar el id de la verificación Kyverum que cancela el flujo manual.
-- Migración EF: 20261212100000_Bug15020_KyverumVerificationIdPrevious. Aditiva, idempotente y reversible (Down en la migración).
--
-- Activar el flujo manual limpia kyverum_verification_id; si la persona terminaba la captura remota después, la aprobación de
-- Kyverum llegaba y no había con qué consultarla/recuperarla. Esta columna guarda el id cancelado. NULL = la fila nunca tuvo
-- verificación Kyverum al activarse (o es anterior a este cambio: el id vive en identity_validation_audit, stage
-- 'kyverum_cancelado_por_manual'). Sin índice único (solo trazabilidad). La RLS y el trigger de auditoría ya cubren la columna.
-- =============================================================================

ALTER TABLE tramites.procedure_instance_biometric_validations
    ADD COLUMN IF NOT EXISTS kyverum_verification_id_previous varchar(200) NULL;

COMMENT ON COLUMN tramites.procedure_instance_biometric_validations.kyverum_verification_id_previous IS
    'Bug #15020: id de la verificación Kyverum cancelada al activar el flujo manual; permite recuperar su aprobación. NULL = no había.';
