-- Bug #15233 — alinea transit_office_id (lo leen los reportes) con el field_value (listado, detalle, FUR).
-- Solo borradores y anulados NUNCA radicados, con un uuid del catálogo. No toca updated_at.
-- Respaldo: audit.audit_logs (old_data->>'transit_office_id'). Idempotente.
SET LOCAL row_security = off;

WITH candidatos AS (
    SELECT fv.procedure_instance_id AS id, o.id AS transit_office_id
      FROM tramites.procedure_instance_field_values fv
      JOIN catalogs.transit_offices o ON o.id::text = lower(btrim(fv.value_text))
     WHERE fv.field_key = 'transit_office_id'
)
UPDATE tramites.procedure_instances pi
   SET transit_office_id = c.transit_office_id
  FROM candidatos c
 WHERE pi.id = c.id
   AND (
        pi.status = 'borrador'
        OR (
            pi.status = 'anulado'
            AND pi.submitted_at IS NULL
            AND NOT EXISTS (
                SELECT 1 FROM tramites.procedure_instance_status_history h
                 WHERE h.procedure_instance_id = pi.id
                   AND h.to_status IN ('preasignacion', 'asignado', 'entregado', 'aprobado', 'rechazado', 'revocado'))
        )
       )
   AND pi.deleted_at IS NULL
   AND pi.transit_office_id IS DISTINCT FROM c.transit_office_id;
