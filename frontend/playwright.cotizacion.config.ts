import { defineConfig, devices } from "playwright/test";

/**
 * Épica #15203 — suite E2E de la cotización del trámite (F1 a F7): navegador, gateway, core-api y PostgreSQL reales; proveedores simulados.
 * Un worker: la sesión es única por usuario y los años tarifarios son globales. Cómo levantarla: `e2e-cotizacion/README.md`.
 */
const SALIDA = process.env.E2E_SALIDA ?? "E:/flit/tmp/e2e-15203";

export default defineConfig({
  testDir: "./e2e-cotizacion",
  outputDir: `${SALIDA}/resultados`,
  timeout: 120_000,
  expect: { timeout: 15_000 },
  workers: 1,
  fullyParallel: false,
  retries: 0,
  globalSetup: "./e2e-cotizacion/global-setup.ts",
  reporter: [["list"], ["json", { outputFile: `${SALIDA}/reporte.json` }], ["html", { outputFolder: `${SALIDA}/html`, open: "never" }]],
  use: {
    ...devices["Desktop Chrome"],
    baseURL: process.env.E2E_BASE_URL ?? "http://localhost:3610",
    actionTimeout: 15_000,
    navigationTimeout: 120_000,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
});
