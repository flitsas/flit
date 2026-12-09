-- Bug #14904 — Diagnóstico SOLO LECTURA: inventario de placas desalineado por «Corregir placa».
--
-- Uso: ejecutar con un rol que vea todos los tenants (p. ej. el rol de plataforma/BYPASSRLS) en una
-- sesión de solo lectura:
--     BEGIN READ ONLY; \i diagnostico-placas-inventario-14904.sql; ROLLBACK;
-- NO modifica nada. No ejecutar contra producción sin autorización: el resultado es el insumo para
-- decidir la corrección de datos (placas viejas que quedaron preasignadas/utilizadas a un trámite que ya
-- tiene otra placa; placas vigentes sin fila de inventario).
--
-- Consulta 1: filas del inventario preasignadas/utilizadas cuyo trámite dueño tiene OTRA placa vigente
--   (placa vigente = field_value 'plate'; si no existe, la columna denormalizada procedure_instances.plate).
-- Consulta 2: trámites con placa asignada por el OT (plate_assigned_at), en asignado/entregado/aprobado, SIN fila de inventario
--   (en el mismo OT) preasignada/utilizada a ellos.

-- 1) Filas del inventario cuya placa difiere de la vigente del trámite dueño.
SELECT d.id                       AS detalle_id,
       d.transit_office_id,
       d.plate                    AS placa_inventario,
       d.state                    AS estado_inventario,
       d.procedure_instance_id,
       p.reference_number,
       p.status                   AS estado_tramite,
       COALESCE(fv.value_text, p.plate) AS placa_vigente_tramite,
       p.plate_updated_at
FROM admin.plate_range_details d
JOIN tramites.procedure_instances p ON p.id = d.procedure_instance_id
LEFT JOIN tramites.procedure_instance_field_values fv
       ON fv.procedure_instance_id = p.id AND fv.field_key = 'plate'
WHERE d.state IN ('preasignada', 'utilizada')
  AND d.procedure_instance_id IS NOT NULL
  AND COALESCE(fv.value_text, p.plate) IS NOT NULL
  AND upper(trim(d.plate)) <> upper(trim(COALESCE(fv.value_text, p.plate)))
ORDER BY d.transit_office_id, d.plate;

-- 2) Trámites con placa vigente sin fila de inventario que la respalde.
SELECT p.id                       AS procedure_instance_id,
       p.reference_number,
       p.status                   AS estado_tramite,
       p.transit_office_id,
       COALESCE(fv.value_text, p.plate) AS placa_vigente_tramite,
       p.plate_updated_at
FROM tramites.procedure_instances p
LEFT JOIN tramites.procedure_instance_field_values fv
       ON fv.procedure_instance_id = p.id AND fv.field_key = 'plate'
WHERE p.deleted_at IS NULL
  -- Solo trámites a los que el OT les asignó placa (ruta de inventario); los demás (traspasos, etc.)
  -- traen placa propia y nunca tienen fila en el inventario.
  AND p.plate_assigned_at IS NOT NULL
  AND p.status IN ('asignado', 'entregado', 'aprobado')
  AND COALESCE(fv.value_text, p.plate) IS NOT NULL
  AND NOT EXISTS (
        SELECT 1
        FROM admin.plate_range_details d
        WHERE d.procedure_instance_id = p.id
          AND d.state IN ('preasignada', 'utilizada')
          AND upper(trim(d.plate)) = upper(trim(COALESCE(fv.value_text, p.plate))))
ORDER BY p.transit_office_id, p.reference_number;
