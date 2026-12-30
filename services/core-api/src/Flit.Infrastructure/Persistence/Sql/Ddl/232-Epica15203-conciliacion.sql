-- =============================================================================
-- Épica #15203 · F7 · HU #15312 — conciliación con la factura del organismo.
-- Importes obligatorios, historial inalterable y cotización del mismo trámite y empresa.
-- Migración: 20261229150000_Epica15203_Conciliacion. Depende de los DDL 229 y 231.
-- ADR-0108 (snapshot de la cotización), Propuesto. Revisión de seguridad: CG-7 y CG-8.
--
-- Excepciones de checklist: A14 — importes en bigint COP (pesos enteros), como el DDL 229. A11 — el UNIQUE de
-- cotizaciones empieza por id porque es el destino de la FK compuesta.
-- No cambia ninguna política RLS ni ningún trigger existente.
--
-- Q-1 (abierta con el PO): con el organismo No disponible no se guarda la factura; por eso el rubro y la
-- diferencia son obligatorios. Si se decide guardarla, esos dos NOT NULL y la igualdad cambian.
--
-- Los NOT NULL, el CHECK y la FK validan las filas existentes: si alguna no cumple, la migración se detiene
-- con el nombre de la columna o restricción y no cambia nada. No corrige datos.
--
-- Bloqueos hasta el fin de la transacción: ACCESS EXCLUSIVE en conciliaciones y en cotizaciones.
--
-- Idempotente. Reversible sin pérdida de datos: Down de la migración.
-- =============================================================================

-- ─────────────────────────────────────────────────────────────────────────────
-- Importes y autor
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE tramites.procedure_instance_quote_reconciliations
    DROP CONSTRAINT IF EXISTS ck_procedure_instance_quote_reconciliations_values,
    DROP CONSTRAINT IF EXISTS fk_procedure_instance_quote_reconciliations_quotes;
ALTER TABLE tramites.procedure_instance_quote_reconciliations
    ALTER COLUMN quoted_organism_amount_cop SET NOT NULL,
    ALTER COLUMN difference_cop SET NOT NULL,
    ALTER COLUMN reconciled_by SET NOT NULL,
    ADD CONSTRAINT ck_procedure_instance_quote_reconciliations_values CHECK (
        invoice_amount_cop BETWEEN 1 AND 999999999999
        AND quoted_organism_amount_cop BETWEEN 0 AND 999999999999
        AND difference_cop = invoice_amount_cop - quoted_organism_amount_cop);

-- ─────────────────────────────────────────────────────────────────────────────
-- CG-8: la cotización conciliada es del mismo trámite y empresa.
-- La FK compuesta reemplaza a la simple y conserva su nombre. La cubre ix_…_quote (quote_id).
-- RESTRICT no impide borrar el trámite: su cascada borra cotizaciones y conciliaciones en la misma sentencia.
-- ─────────────────────────────────────────────────────────────────────────────

ALTER TABLE tramites.procedure_instance_quotes
    DROP CONSTRAINT IF EXISTS uq_procedure_instance_quotes_id_instance_tenant;
ALTER TABLE tramites.procedure_instance_quotes
    ADD CONSTRAINT uq_procedure_instance_quotes_id_instance_tenant UNIQUE (id, procedure_instance_id, tenant_id);

ALTER TABLE tramites.procedure_instance_quote_reconciliations
    ADD CONSTRAINT fk_procedure_instance_quote_reconciliations_quotes
        FOREIGN KEY (quote_id, procedure_instance_id, tenant_id)
        REFERENCES tramites.procedure_instance_quotes (id, procedure_instance_id, tenant_id)
        ON DELETE RESTRICT ON UPDATE RESTRICT;

-- ─────────────────────────────────────────────────────────────────────────────
-- CG-7: una conciliación no se edita; solo deja de ser la vigente.
-- Compara la fila completa menos lo permitido: una columna nueva queda protegida sin tocar la función.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE OR REPLACE FUNCTION tramites.trg_quote_reconciliation_immutable() RETURNS trigger
LANGUAGE plpgsql
SECURITY INVOKER
SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_permitidas CONSTANT text[] := ARRAY['is_current', 'updated_at', 'updated_by', 'row_version'];
BEGIN
    IF (to_jsonb(NEW) - v_permitidas) IS DISTINCT FROM (to_jsonb(OLD) - v_permitidas) THEN
        RAISE EXCEPTION 'Una conciliación es historial y no se edita: se registra una nueva (id=%).', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = TG_NAME;
    END IF;
    RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS tr_procedure_instance_quote_reconciliations_immutable
    ON tramites.procedure_instance_quote_reconciliations;
CREATE TRIGGER tr_procedure_instance_quote_reconciliations_immutable
    BEFORE UPDATE ON tramites.procedure_instance_quote_reconciliations
    FOR EACH ROW EXECUTE FUNCTION tramites.trg_quote_reconciliation_immutable();

COMMENT ON COLUMN tramites.procedure_instance_quote_reconciliations.note IS
    'Sin uso: texto libre que se copiaría a audit.audit_logs.';
