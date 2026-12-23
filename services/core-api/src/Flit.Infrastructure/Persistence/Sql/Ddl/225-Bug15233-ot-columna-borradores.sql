-- Bug #15233 — la columna del organismo (transit_office_id) de borradores y anulados se alinea con el
-- field_value transit_office_id, que es lo que muestran listado, detalle y FUR. Los reportes leen la columna.
--
-- Solo borradores, y anulados que NUNCA se radicaron (sin submitted_at ni paso por un estado del organismo:
-- la columna de un anulado radicado conserva el organismo que lo recibió). Sin borrado lógico, con un field_value que sea un uuid del catálogo.
-- No toca las claves transit_office_actual_* ni _destino_*, ni ningún otro estado, ni los field_values, ni
-- updated_at (no reordena listados).
--
-- Respaldo: el trigger de auditoría guarda la fila completa anterior en audit.audit_logs
-- (schema_name='tramites', table_name='procedure_instances', action='U'; old_data->>'transit_office_id').
-- Todas las filas de la reparación comparten changed_at.
--
-- Idempotente y reaplicable: en la segunda pasada no queda ninguna fila distinta.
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
