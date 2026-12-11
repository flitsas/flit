-- =============================================================================
-- HU #14910 — cambio masivo asignado → entregado. Marcador enforced del permiso nuevo
-- tramites.enviar-al-ot.masivo = 'true': la API lo exige en /api/v1/tramites/envio-ot-masivo/* (EnvioOtMasivoEndpoints,
-- RequireModulePermission). Lo siembra DevelopmentAuthSeeder (SeedEnvioOtMasivoPermissionsAsync); el seeder reaplica este
-- script al terminar para clasificar el permiso recién creado. Lo leen el seeder y PermisosEnforcedArchitectureTests.
-- Idempotente: UPDATE solo si cambia.
-- =============================================================================
UPDATE security.permissions p
   SET enforced = v.enforced
  FROM (VALUES
        ('tramites.enviar-al-ot.masivo', 'true')
       ) AS v(slug, enforced)
 WHERE p.slug = v.slug
   AND p.enforced IS DISTINCT FROM v.enforced;
