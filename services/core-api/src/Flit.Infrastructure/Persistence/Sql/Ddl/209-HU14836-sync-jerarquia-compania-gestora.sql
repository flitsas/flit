-- =============================================================================
-- HU #14836 (Épica FLITO #14821; contrapartida de ADR-0057 / Épica #12235) — contrato v3.5 del feed de
-- sincronización externa: companiaGestora suma tipo, parentTenantId y parentNit del padre VIGENTE.
--
-- El feed lee identity.tenants al momento de la consulta, así que el dato siempre sale vigente. Lo que
-- faltaba era AVISAR: un cambio de la jerarquía no tocaba ningún trámite, no movía sync_version y FLITO no
-- se enteraba de una desvinculación (el cursor solo ve trámites con versión nueva).
--
-- Este trigger, AFTER UPDATE sobre identity.tenants, «toca» los trámites afectados con el mismo patrón que
-- las tablas hijas (DDL 123): UPDATE de sync_changed_at, y el trigger BEFORE tr_procedure_instances_sync_stamp
-- asigna sync_version nueva, sync_xact y registra el aviso a FLITO (DDL 136). row_version y auditoría del
-- trámite no cambian (fn_procedure_instance_solo_sync).
--
-- Cuándo dispara (solo si cambia el valor, nunca por un UPDATE que deja igual esas columnas):
--   * parent_tenant_id  → vincular, desvincular o cambiar de padre: se tocan los trámites del propio cliente.
--   * tenant_type       → cambio de tipo: se tocan los trámites del propio cliente.
--   * tax_id            → el NIT del padre viaja en cada trámite de sus hijos: se tocan los trámites de los
--                         hijos vigentes. (El NIT del propio cliente ya viaja hoy en nit; no se amplía el
--                         alcance de v3.4 a sus trámites.)
--
-- Alcance de lo que se toca: igual que el feed — radicados al menos una vez (historial en preasignacion /
-- entregado), no migrados desde FLIT 1 y no de «Persona Natural». Los demás nunca se entregan; tocarlos
-- sería trabajo en vano. Eliminados lógicos sí se tocan: el tombstone también lleva companiaGestora.
--
-- Costo: proporcional a los trámites de la compañía afectada. Es un cambio administrativo y raro
-- (exclusivo SuperAdmin) y los trámites ya tocados en la misma transacción se saltan.
--
-- Aditiva, idempotente y reaplicable. Reversible: ver Down de la migración.
-- =============================================================================

CREATE OR REPLACE FUNCTION identity.trg_tenant_sync_hierarchy_touch() RETURNS trigger AS $$
BEGIN
    -- Trámites del propio cliente: cambió su padre o su tipo.
    IF NEW.parent_tenant_id IS DISTINCT FROM OLD.parent_tenant_id
       OR NEW.tenant_type IS DISTINCT FROM OLD.tenant_type THEN
        UPDATE tramites.procedure_instances p SET sync_changed_at = now()
         WHERE p.tenant_id = NEW.id
           AND p.is_migrated = false
           AND p.tenant_id <> '00000000-0000-0000-0000-0000000f1171'
           AND p.sync_xact IS DISTINCT FROM pg_current_xact_id()
           AND EXISTS (SELECT 1
                         FROM tramites.procedure_instance_status_history h
                        WHERE h.procedure_instance_id = p.id
                          AND h.to_status IN ('preasignacion', 'entregado'));
    END IF;

    -- Trámites de los hijos vigentes: cambió el NIT del padre que viaja en ellos.
    IF NEW.tax_id IS DISTINCT FROM OLD.tax_id THEN
        UPDATE tramites.procedure_instances p SET sync_changed_at = now()
         WHERE p.tenant_id IN (SELECT c.id FROM identity.tenants c WHERE c.parent_tenant_id = NEW.id)
           AND p.is_migrated = false
           AND p.tenant_id <> '00000000-0000-0000-0000-0000000f1171'
           AND p.sync_xact IS DISTINCT FROM pg_current_xact_id()
           AND EXISTS (SELECT 1
                         FROM tramites.procedure_instance_status_history h
                        WHERE h.procedure_instance_id = p.id
                          AND h.to_status IN ('preasignacion', 'entregado'));
    END IF;

    RETURN NULL;
END;
$$ LANGUAGE plpgsql;

COMMENT ON FUNCTION identity.trg_tenant_sync_hierarchy_touch() IS
    'HU #14836. Mueve sync_version de los trámites afectados cuando cambia el padre, el tipo o el NIT de una compañía, para que el feed externo (v3.5) entregue la jerarquía vigente.';

DROP TRIGGER IF EXISTS tr_tenants_sync_hierarchy_touch ON identity.tenants;
CREATE TRIGGER tr_tenants_sync_hierarchy_touch
    AFTER UPDATE OF parent_tenant_id, tenant_type, tax_id ON identity.tenants
    FOR EACH ROW
    WHEN (OLD.parent_tenant_id IS DISTINCT FROM NEW.parent_tenant_id
          OR OLD.tenant_type IS DISTINCT FROM NEW.tenant_type
          OR OLD.tax_id IS DISTINCT FROM NEW.tax_id)
    EXECUTE FUNCTION identity.trg_tenant_sync_hierarchy_touch();
