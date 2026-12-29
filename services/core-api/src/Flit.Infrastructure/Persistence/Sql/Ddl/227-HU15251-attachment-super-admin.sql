-- HU #15251 (Feature #15248, épica #14659) — marca de «documento puesto o reemplazado por el Super Admin».
-- Migración: 20261228130000_HU15251_AttachmentSuperAdmin
--
-- Con ella ningún proceso posterior (regeneración, cargas del gestor, portal, licencia de tránsito, prenda, cambio de
-- actores) pisa, duplica ni borra ese archivo (ADR-0105). `source` no sirve para distinguirlo: el gestor también
-- carga como 'user'.
--
-- El relleno marca los adjuntos que ya entraron por «Actualizar documento» (evento documento_cargado_admin).
--
-- Idempotente y reaplicable.

ALTER TABLE tramites.procedure_instance_attachments
    ADD COLUMN IF NOT EXISTS is_super_admin_upload boolean NOT NULL DEFAULT false;

COMMENT ON COLUMN tramites.procedure_instance_attachments.is_super_admin_upload IS
    'HU #15251: lo puso o reemplazó un Super Admin con «Actualizar documento»; ningún proceso posterior lo pisa ni borra.';

DO $$
DECLARE
    v_row_security text := current_setting('row_security');
BEGIN
    -- Un rol al que RLS le filtre filas debe FALLAR aquí, no «marcar» cero y darse por hecho.
    PERFORM set_config('row_security', 'off', true);

    UPDATE tramites.procedure_instance_attachments a
       SET is_super_admin_upload = true
      FROM tramites.procedure_instance_events e
     WHERE e.tipo = 'documento_cargado_admin'
       AND e.procedure_instance_id = a.procedure_instance_id
       AND e.tenant_id = a.tenant_id
       AND e.payload ->> 'attachmentId' = a.id::text
       AND NOT a.is_super_admin_upload;

    PERFORM set_config('row_security', v_row_security, true);
END $$;
