-- Épica FLITO #15142 — contrato v3.6 del feed externo: la prenda viaja en cada ítem, así que un cambio en
-- tramites.procedure_instance_prenda también mueve la versión del trámite. Misma función y mismos triggers
-- por sentencia que las demás tablas hijas (DDL 123).
--
-- No reemite los trámites que ya tenían prenda: solo avisa de los cambios posteriores.
--
-- Aditiva, idempotente y reaplicable. Reversible: ver Down de la migración.

DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_ins ON tramites.procedure_instance_prenda;
CREATE TRIGGER tr_procedure_instance_prenda_sync_touch_ins AFTER INSERT ON tramites.procedure_instance_prenda
    REFERENCING NEW TABLE AS new_rows FOR EACH STATEMENT
    EXECUTE FUNCTION tramites.trg_procedure_child_sync_touch();

DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_upd ON tramites.procedure_instance_prenda;
CREATE TRIGGER tr_procedure_instance_prenda_sync_touch_upd AFTER UPDATE ON tramites.procedure_instance_prenda
    REFERENCING OLD TABLE AS old_rows NEW TABLE AS new_rows FOR EACH STATEMENT
    EXECUTE FUNCTION tramites.trg_procedure_child_sync_touch();

DROP TRIGGER IF EXISTS tr_procedure_instance_prenda_sync_touch_del ON tramites.procedure_instance_prenda;
CREATE TRIGGER tr_procedure_instance_prenda_sync_touch_del AFTER DELETE ON tramites.procedure_instance_prenda
    REFERENCING OLD TABLE AS old_rows FOR EACH STATEMENT
    EXECUTE FUNCTION tramites.trg_procedure_child_sync_touch();
