-- HU #15253 (Feature #15248, épica #14659) — la línea de Auditoría del cambio de documento es inalterable.
-- Migración: 20261228140000_HU15253_AuditoriaDocumentoInalterable
--
-- La tabla admin.tenant_config_audit_logs no es de solo inserción para sus demás líneas: el candado aplica únicamente a
-- las de entity_name = 'tramite_documento' (UPDATE y DELETE, incluido el borrado en cascada de su compañía).
--
-- Idempotente y reaplicable.

CREATE OR REPLACE FUNCTION admin.trg_tramite_documento_audit_immutable() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'La auditoría del cambio de documentos es de solo inserción: no se permite % (id=%)', TG_OP, OLD.id
        USING ERRCODE = 'check_violation';
END; $$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS tr_tenant_config_audit_logs_documento_immutable ON admin.tenant_config_audit_logs;
CREATE TRIGGER tr_tenant_config_audit_logs_documento_immutable
    BEFORE UPDATE OR DELETE ON admin.tenant_config_audit_logs
    FOR EACH ROW WHEN (OLD.entity_name = 'tramite_documento')
    EXECUTE FUNCTION admin.trg_tramite_documento_audit_immutable();
