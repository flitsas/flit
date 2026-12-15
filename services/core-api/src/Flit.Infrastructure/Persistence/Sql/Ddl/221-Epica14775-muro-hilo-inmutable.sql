-- ─────────────────────────────────────────────────────────────────────────────
-- Épica #14775 · F#15070 · HU #15072 (A1, AC «un mensaje no puede pertenecer a
-- dos hilos») — ADR-0102 (Propuesto).
--
--   tramites.procedure_instance_messages
--     + tr_pi_messages_thread_immutable  BEFORE UPDATE OF thread: rechaza mover
--       un mensaje de un hilo a otro (23514 check_violation). El aislamiento entre
--       canales (G1) no puede depender solo de la aplicación: el repositorio
--       desactiva la RLS en su transacción (row_security = off).
--
-- Solo se rechaza el CAMBIO de un hilo ya asignado: asignar el primero a una
-- fila sin hilo (backfill del DDL 220, OLD.thread IS NULL) sigue permitido, así
-- el 220 se puede volver a aplicar. Editar el cuerpo no toca la columna y no
-- dispara el trigger. Una «copia» a otro hilo con el mismo id falla por la PK.
--
-- IDEMPOTENTE: CREATE OR REPLACE FUNCTION + DROP TRIGGER IF EXISTS / CREATE.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE OR REPLACE FUNCTION tramites.trg_pi_messages_thread_immutable() RETURNS trigger AS $$
BEGIN
    IF OLD.thread IS NOT NULL AND NEW.thread IS DISTINCT FROM OLD.thread THEN
        RAISE EXCEPTION 'tramites.procedure_instance_messages: un mensaje no cambia de hilo (id=%)', OLD.id
            USING ERRCODE = 'check_violation';
    END IF;
    RETURN NEW;
END; $$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS tr_pi_messages_thread_immutable ON tramites.procedure_instance_messages;
CREATE TRIGGER tr_pi_messages_thread_immutable
    BEFORE UPDATE OF thread ON tramites.procedure_instance_messages
    FOR EACH ROW EXECUTE FUNCTION tramites.trg_pi_messages_thread_immutable();

COMMENT ON FUNCTION tramites.trg_pi_messages_thread_immutable() IS
    'Épica #14775 / HU #15072 — el hilo de un mensaje del muro es inmutable una vez asignado (G1).';
