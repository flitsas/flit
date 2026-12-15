-- ─────────────────────────────────────────────────────────────────────────────
-- Épica #14676 (Feature #15008, HU #15009) — configuración global de Plataforma de la carga masiva de documentos:
-- interruptor de OCR (encendido por defecto) y tamaño máximo del zip (200 MB por defecto, 20 MB a 1 GB).
-- Migración EF: 20261211130000_Epica14676_CargaDocumentosOcrInterruptor. ADR-0100, sub-decisión B.
--
-- Fila única de plataforma, SIN tenant_id ni RLS (deliberado), igual que admin.dr_flit_settings (DDL 207).
-- El permiso carga_documentos_ocr.manage (solo SuperAdmin) lo siembra DevelopmentAuthSeeder; su marcador enforced está en
-- 216-Epica14676-carga-documentos-ocr-enforced.sql.
-- IDEMPOTENTE: CREATE IF NOT EXISTS + INSERT ... WHERE NOT EXISTS.
-- ─────────────────────────────────────────────────────────────────────────────

CREATE TABLE IF NOT EXISTS admin.carga_documentos_ocr_settings (
    id uuid NOT NULL DEFAULT uuidv7(),
    CONSTRAINT pk_carga_documentos_ocr_settings PRIMARY KEY (id),

    -- true = la carga masiva lee cada archivo con OCR (valor inicial). false = se carga sin OCR.
    ocr_enabled boolean NOT NULL DEFAULT true,

    -- Tamaño máximo del zip de la carga masiva, en MB. 200 por defecto; rango 20 a 1024 (1 GB).
    max_zip_mb integer NOT NULL DEFAULT 200
        CONSTRAINT ck_carga_documentos_ocr_settings_zip CHECK (max_zip_mb BETWEEN 20 AND 1024),

    -- Motivo del último cambio (obligatorio al cambiar; NULL en la fila sembrada).
    reason text NULL
        CONSTRAINT ck_carga_documentos_ocr_settings_reason CHECK (reason IS NULL OR length(reason) <= 500),

    row_version bigint NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz,
    updated_by uuid,
    updated_by_name text
);

CREATE UNIQUE INDEX IF NOT EXISTS uq_carga_documentos_ocr_settings_singleton
  ON admin.carga_documentos_ocr_settings ((true));

DROP TRIGGER IF EXISTS tr_carga_documentos_ocr_settings_row_version ON admin.carga_documentos_ocr_settings;
CREATE TRIGGER tr_carga_documentos_ocr_settings_row_version
  BEFORE UPDATE ON admin.carga_documentos_ocr_settings
  FOR EACH ROW EXECUTE FUNCTION public.trg_row_version();

DROP TRIGGER IF EXISTS tr_carga_documentos_ocr_settings_audit ON admin.carga_documentos_ocr_settings;
CREATE TRIGGER tr_carga_documentos_ocr_settings_audit
  AFTER INSERT OR UPDATE OR DELETE ON admin.carga_documentos_ocr_settings
  FOR EACH ROW EXECUTE FUNCTION public.trg_audit_log();

COMMENT ON TABLE admin.carga_documentos_ocr_settings IS
  'Épica #14676 (HU #15009) — interruptor global de OCR y límite de zip de la carga masiva de documentos. Fila única. Global de plataforma: sin tenant_id ni RLS.';
COMMENT ON COLUMN admin.carga_documentos_ocr_settings.ocr_enabled IS
  'true = la carga masiva lee cada archivo con OCR; false = se carga sin OCR. No afecta el OCR dentro del trámite. Semilla true.';
COMMENT ON COLUMN admin.carga_documentos_ocr_settings.max_zip_mb IS
  'Tamaño máximo del zip de la carga masiva en MB (20 a 1024). Semilla 200.';
COMMENT ON COLUMN admin.carga_documentos_ocr_settings.reason IS
  'Motivo del último cambio, escrito por el Super Admin (máx. 500).';
COMMENT ON COLUMN admin.carga_documentos_ocr_settings.row_version IS
  'Lo incrementa tr_carga_documentos_ocr_settings_row_version.';

INSERT INTO admin.carga_documentos_ocr_settings (ocr_enabled, max_zip_mb)
SELECT true, 200
WHERE NOT EXISTS (SELECT 1 FROM admin.carga_documentos_ocr_settings);
