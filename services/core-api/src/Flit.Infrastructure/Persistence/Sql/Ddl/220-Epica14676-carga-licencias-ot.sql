-- =============================================================================
-- Épica #14676 (HU #15066, ADR-0100 adenda «licencias del OT») — el lote de carga masiva admite un segundo TIPO: las
-- Licencias de Tránsito que el organismo de tránsito adjunta a trámites Entregados o Aprobados. Cambio ADITIVO sobre las tablas
-- del DDL 217: dos columnas con valor por defecto, así los lotes y archivos existentes siguen siendo «documentos» sin tocar filas.
--   · carga_documentos_batches.kind          'documentos' (por defecto) | 'licencias_ot'
--   · carga_documentos_files.assign_source   cómo se asignó el archivo a su trámite (solo licencias_ot; NULL = sin asignar)
-- No cambia el índice «un lote activo por principal»: una persona sigue con UNA carga en curso, sea del tipo que sea.
-- Idempotente. Migración EF: 20261214110000_Epica14676_CargaLicenciasOt (atributos inline, sin Designer).
-- =============================================================================
ALTER TABLE tramites.carga_documentos_batches
    ADD COLUMN IF NOT EXISTS kind text NOT NULL DEFAULT 'documentos';

ALTER TABLE tramites.carga_documentos_batches DROP CONSTRAINT IF EXISTS ck_cd_batches_kind;
ALTER TABLE tramites.carga_documentos_batches ADD CONSTRAINT ck_cd_batches_kind CHECK (kind IN ('documentos', 'licencias_ot'));

ALTER TABLE tramites.carga_documentos_files
    ADD COLUMN IF NOT EXISTS assign_source text NULL;

ALTER TABLE tramites.carga_documentos_files DROP CONSTRAINT IF EXISTS ck_cd_files_assign_source;
ALTER TABLE tramites.carga_documentos_files ADD CONSTRAINT ck_cd_files_assign_source CHECK
    (assign_source IS NULL OR assign_source IN ('nombre_id', 'nombre_placa', 'nombre_vin', 'ocr_placa', 'ocr_vin', 'fila'));
