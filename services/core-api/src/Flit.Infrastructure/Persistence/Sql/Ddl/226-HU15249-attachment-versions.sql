-- HU #15249 (Feature #15248, épica #14659) — almacén reservado de versiones anteriores de documentos (ADR-0105).
-- Migración: 20261228120000_HU15249_AttachmentVersions
--
--  * Tabla aparte de solo inserción: el adjunto que el Super Admin reemplaza SALE de
--    procedure_instance_attachments y entra aquí con motivo, autor, fecha y hash. El binario no se toca.
--  * UPDATE y DELETE rechazados por tr_procedure_instance_attachment_versions_immutable (patrón DDL 113).
--  * FK al trámite SIN cascada: borrar físicamente un trámite con versiones falla.
--  * Excepciones documentadas al checklist: A5/A6 sin updated_*/deleted_* (nada se actualiza ni se borra;
--    uploaded_* y replaced_* hacen de created_*); row_version se conserva por convención, sin trigger
--    BEFORE UPDATE; uploaded_by/replaced_by sin FK a identity.users (igual que la tabla de adjuntos).
--  * Al final, migración de datos de las versiones creadas con «Actualizar documento» (Bug #14604).
--
-- Idempotente y reaplicable.

CREATE TABLE IF NOT EXISTS tramites.procedure_instance_attachment_versions (
    id                        uuid          NOT NULL,
    CONSTRAINT pk_procedure_instance_attachment_versions PRIMARY KEY (id),
    tenant_id                 uuid          NOT NULL,
    procedure_instance_id     uuid          NOT NULL,
    tipo                      varchar(40)   NOT NULL,
    filename                  varchar(500)  NOT NULL,
    mimetype                  varchar(150)  NOT NULL,
    size_bytes                bigint        NOT NULL,
    sha256                    varchar(64)   NOT NULL,
    storage_path              varchar(1000) NOT NULL,
    source                    varchar(20)   NOT NULL,
    provider                  varchar(40)   NULL,
    ocr_status                varchar(20)   NULL,
    ocr_reason                varchar(30)   NULL,
    uploaded_at               timestamptz   NOT NULL,
    uploaded_by               uuid          NULL,
    replaced_at               timestamptz   NOT NULL DEFAULT now(),
    replaced_by               uuid          NULL,
    motivo                    varchar(1000) NOT NULL,
    replacement_attachment_id uuid          NULL,
    row_version               bigint        NOT NULL DEFAULT 0,
    CONSTRAINT ck_procedure_instance_attachment_versions_motivo
        CHECK (btrim(motivo, E' \t\r\n') <> ''),
    CONSTRAINT fk_procedure_instance_attachment_versions_tenants
        FOREIGN KEY (tenant_id) REFERENCES identity.tenants(id) ON DELETE RESTRICT ON UPDATE RESTRICT,
    CONSTRAINT fk_procedure_instance_attachment_versions_procedure_instances
        FOREIGN KEY (procedure_instance_id) REFERENCES tramites.procedure_instances(id)
        ON DELETE RESTRICT ON UPDATE RESTRICT
);

CREATE INDEX IF NOT EXISTS ix_procedure_instance_attachment_versions_tenant_id_instance
    ON tramites.procedure_instance_attachment_versions (tenant_id, procedure_instance_id);

ALTER TABLE tramites.procedure_instance_attachment_versions ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS tenant_isolation ON tramites.procedure_instance_attachment_versions;
CREATE POLICY tenant_isolation ON tramites.procedure_instance_attachment_versions
    USING (
        NULLIF(current_setting('app.is_superadmin', true), '') = 'true'
        OR tenant_id = NULLIF(current_setting('app.current_tenant_id', true), '')::uuid
    );

CREATE OR REPLACE FUNCTION tramites.trg_attachment_versions_immutable() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'tramites.procedure_instance_attachment_versions es de solo inserción: no se permite % (id=%)', TG_OP, OLD.id
        USING ERRCODE = 'check_violation';
END; $$ LANGUAGE plpgsql;

DROP TRIGGER IF EXISTS tr_procedure_instance_attachment_versions_immutable
    ON tramites.procedure_instance_attachment_versions;
CREATE TRIGGER tr_procedure_instance_attachment_versions_immutable
    BEFORE UPDATE OR DELETE ON tramites.procedure_instance_attachment_versions
    FOR EACH ROW EXECUTE FUNCTION tramites.trg_attachment_versions_immutable();

DROP TRIGGER IF EXISTS tr_procedure_instance_attachment_versions_audit
    ON tramites.procedure_instance_attachment_versions;
CREATE TRIGGER tr_procedure_instance_attachment_versions_audit
    AFTER INSERT ON tramites.procedure_instance_attachment_versions
    FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

COMMENT ON TABLE tramites.procedure_instance_attachment_versions IS
    'HU #15249 (ADR-0105): versiones anteriores de documentos reemplazados por el Super Admin. Solo inserción; no la lee ninguna vista del trámite.';
COMMENT ON COLUMN tramites.procedure_instance_attachment_versions.id IS
    'Mismo id que tenía el adjunto en tramites.procedure_instance_attachments.';
COMMENT ON COLUMN tramites.procedure_instance_attachment_versions.filename IS '@pii:medium';
COMMENT ON COLUMN tramites.procedure_instance_attachment_versions.storage_path IS
    '@pii:medium Ruta del binario conservado en el almacenamiento; no se borra.';
COMMENT ON COLUMN tramites.procedure_instance_attachment_versions.motivo IS
    '@pii:medium Motivo escrito por quien reemplazó (texto libre).';
COMMENT ON COLUMN tramites.procedure_instance_attachment_versions.replacement_attachment_id IS
    'Adjunto que lo reemplazó (sin FK: a su vez puede ser reemplazado y pasar a esta tabla).';

-- Migración de datos (AC3). Solo lo que señalan los eventos documento_cargado_admin en previousAttachmentIds y
-- sigue marcado histórico CON un vigente del mismo tipo en el trámite (si no lo hay, ese histórico es hoy el
-- documento efectivo y no se mueve). Lo del sistema y de la compañía no se mueve. Los históricos por revocatoria no figuran ahí; lo referenciado por una solicitud de
-- revocatoria (FK RESTRICT, DDL 115) se queda donde está. Copiar, verificar y borrar en la misma sentencia.
DO $$
DECLARE
    v_uuid CONSTANT text := '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$';
    v_candidatas bigint;
    v_copiadas   bigint;
    v_borradas   bigint;
    v_row_security text := current_setting('row_security');
BEGIN
    -- Un rol al que RLS le filtre filas debe FALLAR aquí, no «migrar» cero y darse por hecho.
    PERFORM set_config('row_security', 'off', true);

    DROP TABLE IF EXISTS pg_temp.tmp_hu15249_versiones;

    CREATE TEMP TABLE tmp_hu15249_versiones ON COMMIT DROP AS
    SELECT DISTINCT ON (a.id)
           a.id,
           e.created_at AS replaced_at,
           e.created_by AS replaced_by,
           left(btrim(e.payload ->> 'observacion', E' \t\r\n'), 1000) AS motivo,
           CASE WHEN e.payload ->> 'attachmentId' ~ v_uuid THEN (e.payload ->> 'attachmentId')::uuid END
               AS replacement_attachment_id
      FROM tramites.procedure_instance_events e
     CROSS JOIN LATERAL jsonb_array_elements_text(
               CASE WHEN jsonb_typeof(e.payload -> 'previousAttachmentIds') = 'array'
                    THEN e.payload -> 'previousAttachmentIds' ELSE '[]'::jsonb END) AS p(id_texto)
      JOIN tramites.procedure_instance_attachments a
        ON a.id = CASE WHEN p.id_texto ~ v_uuid THEN p.id_texto::uuid END
       AND a.procedure_instance_id = e.procedure_instance_id
       AND a.tenant_id = e.tenant_id
     WHERE e.tipo = 'documento_cargado_admin'
       AND a.is_historico
       AND lower(coalesce(a.source, '')) NOT IN ('system', 'company')
       AND EXISTS (
               SELECT 1 FROM tramites.procedure_instance_attachments vig
                WHERE vig.procedure_instance_id = a.procedure_instance_id
                  AND lower(vig.tipo) = lower(a.tipo)
                  AND vig.is_historico = false)
       AND btrim(coalesce(e.payload ->> 'observacion', ''), E' \t\r\n') <> ''
       AND NOT EXISTS (
               SELECT 1 FROM tramites.procedure_revocation_requests r
                WHERE r.support_document_id = a.id OR r.decision_document_id = a.id)
     ORDER BY a.id, e.created_at;

    SELECT count(*) INTO v_candidatas FROM tmp_hu15249_versiones;

    INSERT INTO tramites.procedure_instance_attachment_versions (
        id, tenant_id, procedure_instance_id, tipo, filename, mimetype, size_bytes, sha256, storage_path,
        source, provider, ocr_status, ocr_reason, uploaded_at, uploaded_by, replaced_at, replaced_by, motivo,
        replacement_attachment_id)
    SELECT a.id, a.tenant_id, a.procedure_instance_id, a.tipo, a.filename, a.mimetype, a.size_bytes, a.sha256,
           a.storage_path, a.source, a.provider, a.ocr_status, a.ocr_reason, a.uploaded_at, a.uploaded_by,
           c.replaced_at, c.replaced_by, c.motivo, c.replacement_attachment_id
      FROM tmp_hu15249_versiones c
      JOIN tramites.procedure_instance_attachments a ON a.id = c.id
    ON CONFLICT (id) DO NOTHING;

    SELECT count(*) INTO v_copiadas
      FROM tmp_hu15249_versiones c
      JOIN tramites.procedure_instance_attachment_versions v ON v.id = c.id;

    IF v_copiadas <> v_candidatas THEN
        RAISE EXCEPTION 'HU15249: % versiones por migrar y % copiadas; no se borra nada', v_candidatas, v_copiadas;
    END IF;

    -- Impronta firmada: mismo soft-delete que las demás rutas de reemplazo (SoftDeleteImprintAudits), antes de que la
    -- FK ON DELETE SET NULL la deje activa y sin adjunto. El snapshot signed_* se conserva.
    UPDATE tramites.vehicle_signature_imprints i
       SET deleted_at = now(), updated_at = now(), attachment_id = NULL
      FROM tmp_hu15249_versiones c
     WHERE i.attachment_id = c.id;

    DELETE FROM tramites.procedure_instance_attachments a
     USING tmp_hu15249_versiones c
     WHERE a.id = c.id;
    GET DIAGNOSTICS v_borradas = ROW_COUNT;

    IF v_borradas <> v_candidatas THEN
        RAISE EXCEPTION 'HU15249: % versiones copiadas y % adjuntos retirados; se revierte', v_candidatas, v_borradas;
    END IF;

    PERFORM set_config('row_security', v_row_security, true);
    RAISE NOTICE 'HU15249: % versiones anteriores pasaron al almacén reservado', v_candidatas;
END $$;
