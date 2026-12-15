-- =============================================================================
-- Épica #14676 (Feature #15000, ruta «ver archivo» de la revisión) — amplía el CHECK de eventos de la traza append-only
-- tramites.carga_documentos_audit con 'archivo_abierto' (Habeas Data, Ley 1581: quién abrió qué archivo del lote y cuándo).
-- El detalle (jsonb) lleva SOLO el id del archivo: nunca el nombre, la placa, el VIN ni el contenido.
-- No toca filas ni otras tablas. Idempotente (DROP IF EXISTS + ADD). Migración EF: 20261214100000_Epica14676_CargaDocumentosAuditArchivoAbierto.
-- =============================================================================
ALTER TABLE tramites.carga_documentos_audit DROP CONSTRAINT IF EXISTS ck_cd_audit_event;
ALTER TABLE tramites.carga_documentos_audit ADD CONSTRAINT ck_cd_audit_event CHECK (event IN
    ('lote_creado', 'analisis_listo', 'lote_confirmado', 'lote_finalizado', 'lote_cancelado',
     'lote_purgado', 'interruptor_ocr_apagado', 'idempotencia_repetida', 'archivo_abierto'));
