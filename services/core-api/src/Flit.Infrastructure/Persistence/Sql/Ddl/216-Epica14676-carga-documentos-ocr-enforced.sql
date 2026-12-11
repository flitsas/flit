-- =============================================================================
-- Épica #14676 (Feature #15008, HU #15009) — marcador enforced = 'excluded' del permiso nuevo carga_documentos_ocr.manage
-- (afecta a TODAS las empresas: nunca se concede por usuario ni por rol de empresa; solo el rol SuperAdmin lo tiene).
-- La API lo exige en /api/v1/admin/platform/carga-documentos-ocr (AdminCargaDocumentosOcrEndpoints). Lo siembra
-- DevelopmentAuthSeeder (SeedCargaDocumentosOcrPermissionsAsync); el seeder reaplica este script al terminar para clasificar el
-- permiso recién creado. Lo leen el seeder y PermisosEnforcedArchitectureTests. Mismo patrón que el DDL 204.
-- Migración EF: 20261211130000_Epica14676_CargaDocumentosOcrInterruptor.
-- Idempotente: UPDATE solo si cambia.
-- =============================================================================
UPDATE security.permissions p
   SET enforced = v.enforced
  FROM (VALUES
        ('carga_documentos_ocr.manage', 'excluded')
       ) AS v(slug, enforced)
 WHERE p.slug = v.slug
   AND p.enforced IS DISTINCT FROM v.enforced;
