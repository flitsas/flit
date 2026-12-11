import path from "node:path";
import { defineConfig, devices } from "@playwright/test";

/**
 * Config LOCAL de Playwright para frontend-iruc (el CI de FLIT no corre Playwright). Misma forma que frontend-impuestos.
 * Se corre desde frontend/, que es quien tiene el paquete `playwright`:
 *
 *   pnpm --dir frontend exec playwright test --config ../frontend-iruc/e2e/playwright.config.ts --project=chromium --workers=1
 *
 * Las credenciales entran solo por variables de entorno. Reportes y trazas van FUERA del repo (E2E_SALIDA).
 */
const RAIZ = path.resolve(__dirname, "../..");
const SALIDA = process.env.E2E_SALIDA ?? path.resolve(RAIZ, "..", "e2e-iruc");

export default defineConfig({
  testDir: __dirname,
  outputDir: path.join(SALIDA, "test-results"),
  timeout: 240_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  retries: 0,
  reporter: [["list"], ["html", { outputFolder: path.join(SALIDA, "html-report"), open: "never" }]],
  use: {
    baseURL: process.env.IRUC_URL ?? "http://127.0.0.1:4040",
    locale: "es-CO",
    timezoneId: "America/Bogota",
    actionTimeout: 20_000,
    navigationTimeout: 45_000,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 800 } } }],
});
