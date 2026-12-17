-- =============================================================================
-- Épica #14777 — el tope de rondas de identidad se congela en cada validación al crearla.
-- Migración EF: 20261216180000_Epica14777_RondasCongeladasAlCrear. Aditiva, idempotente y reversible.
--
-- El configurador global (admin.identity_rounds_config) seguía leyéndose en vivo, así que un cambio
-- reescribía el tope de todas las validaciones. Estas columnas guardan el cupo vigente en el alta.
-- Las filas que ya existen se rellenan con el configurador de este momento: a partir de aquí, un
-- cambio solo entra en las validaciones que se creen después. La RLS y el trigger de auditoría de la
-- tabla ya cubren las columnas nuevas.
-- =============================================================================

ALTER TABLE tramites.procedure_instance_biometric_validations
    ADD COLUMN IF NOT EXISTS rondas_maximas_aplicables integer,
    ADD COLUMN IF NOT EXISTS limite_rondas_activo boolean;

UPDATE tramites.procedure_instance_biometric_validations AS v
SET rondas_maximas_aplicables = c.rondas_maximas,
    limite_rondas_activo = c.limite_activo
FROM admin.identity_rounds_config AS c
WHERE c.id = 1
  AND v.rondas_maximas_aplicables IS NULL;

UPDATE tramites.procedure_instance_biometric_validations
SET rondas_maximas_aplicables = 3
WHERE rondas_maximas_aplicables IS NULL;

UPDATE tramites.procedure_instance_biometric_validations
SET limite_rondas_activo = true
WHERE limite_rondas_activo IS NULL;

ALTER TABLE tramites.procedure_instance_biometric_validations
    ALTER COLUMN rondas_maximas_aplicables SET DEFAULT 3,
    ALTER COLUMN rondas_maximas_aplicables SET NOT NULL,
    ALTER COLUMN limite_rondas_activo SET DEFAULT true,
    ALTER COLUMN limite_rondas_activo SET NOT NULL;

ALTER TABLE tramites.procedure_instance_biometric_validations
    DROP CONSTRAINT IF EXISTS ck_biometric_validations_rondas_aplicables;

ALTER TABLE tramites.procedure_instance_biometric_validations
    ADD CONSTRAINT ck_biometric_validations_rondas_aplicables
    CHECK (rondas_maximas_aplicables BETWEEN 1 AND 10);

COMMENT ON COLUMN tramites.procedure_instance_biometric_validations.rondas_maximas_aplicables IS
    'Épica #14777: tope de rondas vigente al crear la validación. Un cambio del configurador no lo reescribe.';

COMMENT ON COLUMN tramites.procedure_instance_biometric_validations.limite_rondas_activo IS
    'Épica #14777: si el límite de rondas estaba activo al crear la validación. Se congela junto con el tope.';
