import { defineConfig, devices } from 'playwright/test';

/**
 * Épica #14416 — medición responsive en los tres anchos de la épica: 375 (celular), 768 (tableta) y
 * 1440 (escritorio). A diferencia de playwright.audit.config.ts, corre sin ventana y sin pausas.
 */
export default defineConfig({
  testDir: './e2e-responsive',
  timeout: 180000,
  globalSetup: './e2e-responsive/calentar.ts',
  expect: { timeout: 15000 },
  use: {
    baseURL: process.env.E2E_BASE_URL ?? 'http://localhost:3000',
    // Sesión real de una cuenta de prueba (cookie cifrada del servidor). Se genera una vez con el login y se
    // guarda en un archivo fuera del repo. Sin esto las pruebas se redirigen al ingreso y fallan.
    storageState: process.env.E2E_STORAGE_STATE,
    headless: true,
    actionTimeout: 20000,
    navigationTimeout: 120000,
  },
  workers: 1,
  projects: [
    {
      name: 'celular-375',
      use: { ...devices['Desktop Chrome'], viewport: { width: 375, height: 812 }, isMobile: false },
    },
    {
      name: 'tableta-768',
      use: { ...devices['Desktop Chrome'], viewport: { width: 768, height: 1024 } },
    },
    {
      name: 'escritorio-1440',
      use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } },
    },
  ],
});
