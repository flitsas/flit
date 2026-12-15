import path from "node:path";
import { defineConfig, devices } from "@playwright/test";

/**
 * Config LOCAL de Playwright para el frontend de Trámites (frontend/, puerto 3000 en la suite). El CI no corre Playwright.
 *
 * Primer uso: muro de mensajes por canal (F#15070 / F#15071, HUs #15076, #15077, #15081 y #15082). Mismo patrón que
 * frontend-diagnostico/e2e: el runner viene del paquete `playwright` de frontend/ y se corre desde ahí:
 *
 *   pnpm --dir frontend exec playwright test --config ../tests/e2e-tramites/playwright.config.ts --workers=1
 *
 * Requiere la suite levantada (`scripts/dev/levantar-diagnostico-local.sh`): hub 4022 (login OIDC), core-api 4003 y Trámites
 * 3000 con FLIT_SESSION_MODE=oidc. Las credenciales y los ids de datos entran SOLO por variables de entorno (ver muro-comun.ts).
 *
 * Sesión única por usuario: el hub invalida la sesión anterior del mismo usuario, así que la corrida va con UN worker
 * (por defecto 1; `--workers=1` en la línea de comandos lo deja explícito). Reportes, trazas y capturas van a
 * .claude/state/ (ignorado por git).
 */
const RAIZ = path.resolve(__dirname, "../..");
export const SALIDA = process.env.E2E_SALIDA ?? path.join(RAIZ, ".claude/state/ola-muro-gestor/evidencias/e2e-local");

export default defineConfig({
  testDir: __dirname,
  testMatch: /\.spec\.ts$/,
  outputDir: path.join(SALIDA, "test-results"),
  timeout: 120_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: Math.min(Number(process.env.E2E_WORKERS ?? 1), 2),
  retries: 0,
  reporter: [["list"], ["html", { outputFolder: path.join(SALIDA, "html-report"), open: "never" }]],
  use: {
    baseURL: process.env.TRAMITES_URL ?? "http://127.0.0.1:3000",
    locale: "es-CO",
    timezoneId: "America/Bogota",
    actionTimeout: 20_000,
    navigationTimeout: 60_000,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
    video: "retain-on-failure",
  },
  projects: [
    {
      name: "chromium",
      use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 800 } },
    },
  ],
});
