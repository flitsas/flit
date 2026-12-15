import { defineConfig, devices } from 'playwright/test';

/**
 * Épica #14676 · HU #15019 — suite E2E de la carga masiva de documentos entre trámites (verificación de los tres enfoques de
 * rol y de seguridad de punta a punta). Corre contra la pila AISLADA que levanta `e2e-carga-documentos/levantar.ps1`
 * (API 4503, frontend 3510, file-manager simulado 4599, OCR simulado 4598). `baseURL` por variable de entorno
 * (`E2E_BASE_URL`); nada apunta al 3000 ni a un almacenamiento real.
 *
 * Proyectos: uno por tema (los nombres de las pruebas empiezan por el AC) y tres anchos para el AC de responsive.
 *   pnpm test:e2e:carga-documentos                      -> pila con OCR simulado que acierta (fase 1)
 *   E2E_OCR_MODO=falla pnpm test:e2e:carga-documentos --grep "AC4"  -> pila con OCR caído (fase 2; levantar.ps1 -Ocr falla)
 */
export default defineConfig({
  testDir: './e2e-carga-documentos',
  testMatch: /.*\.spec\.ts/,
  outputDir: 'test-results/carga-documentos',
  timeout: 240_000,
  expect: { timeout: 20_000 },
  workers: 1,
  fullyParallel: false,
  globalSetup: './e2e-carga-documentos/global-setup.ts',
  reporter: [['list'], ['json', { outputFile: 'test-results/carga-documentos-reporte.json' }]],
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:3510',
    headless: true,
    actionTimeout: 30_000,
    navigationTimeout: 120_000,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [
    { name: 'escritorio-1440', testIgnore: /ac11-responsive/, use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
    { name: 'celular-375', testMatch: /ac11-responsive/, use: { ...devices['Desktop Chrome'], viewport: { width: 375, height: 812 } } },
    { name: 'tableta-768', testMatch: /ac11-responsive/, use: { ...devices['Desktop Chrome'], viewport: { width: 768, height: 1024 } } },
    { name: 'escritorio-1440-responsive', testMatch: /ac11-responsive/, use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } },
  ],
});
