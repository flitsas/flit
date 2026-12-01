import { expect, test, type Page, type Response } from "@playwright/test";
import { reescribir } from "./ola-ux-comun";
import { CLIENTE, entrar, exigirCliente, fallarUnaVez, placaFicticia, prefijoFicticio, sembrarExpress, sembrarMasivo } from "./saneamiento-comun";

/**
 * HU #14806 (F#14800, épica #14776) — contador de consultas en vivo en el tablero del lote.
 * Fuente de literales: .claude/state/epica-14776/f14800-spec-ui.md §4 y components/tablero/ContadorConsultas.tsx.
 *
 * Escrito en la Fase 2 (qa-agent modo E) y SIN ejecutar: el plan de la épica deja Playwright fuera de la corrida; QA lo corre
 * después sobre el ambiente. Necesita la suite local con simulación (scripts/dev/levantar-diagnostico-local.sh simulado) o DEV
 * con la simulación de core-consultas encendida. Escenario por el último carácter del identificador (saneamiento-comun.ts):
 * 1 = consulta exitosa; 8 = RUNT con respuesta inválida (error definitivo: el lote termina con errores).
 *
 * Modo de la API: la suite real. `page.route` solo para (a) inyectar el estimado en GET /avance cuando la compañía de
 * E2E_USUARIO no tiene `estimado_consultas = ANTES_DE_LANZAR` (variación dentro del contrato F#14800 v2) y (b) tumbar GET
 * /avance para el estado de error de lectura. Cada uso lo dice el test.
 *
 * Variables: E2E_USUARIO / E2E_CLAVE (compañía con diagnosticos.crear y diagnosticos.ver). Sesión única: correr con
 * `--workers=1` si va junto a otros archivos (cabecera de playwright.config.ts).
 *
 * Lista congelada: nombres accesibles y textos de los que depende este spec.
 *   - region «Avance del lote» · region «Consultas del diagnóstico» (section aria-labelledby, h3)
 *   - progressbar «Consultas realizadas» (aria-valuenow / aria-valuemax / aria-valuetext)
 *   - texto «{r} de {t} consultas realizadas · faltan {k}» (singulares «1 consulta realizada», «falta 1»)
 *   - texto «{c} completadas · {e} con error · {n} no aplican · {x} en curso · {p} pendientes» (sin «en curso»/«pendientes» al terminar)
 *   - status «Consultas: Completado» / «Consultas: Completado con errores»
 *   - texto «{t} de {t} consultas realizadas» y, con errores, « · {e} con error»
 *   - heading «Estimado de consultas» (EstimadoConsultas, solo con ANTES_DE_LANZAR)
 *   - alerta «Se detuvo la actualización del contador» · «No se pudo leer el avance de las consultas. Lo que ves es la última lectura.» · button «Reintentar»
 */

test.describe.configure({ mode: "serial" });

const AVANCE = /\/api\/v1\/diagnostico\/diagnosticos\/[0-9a-f-]{36}\/avance(\?|$)/i;
/** «{r} de {t} consultas realizadas · faltan {k}» o con los singulares. */
const EN_CURSO = /^(\d+) de (\d+) consultas? realizadas? · (?:faltan (\d+)|falta (1))$/;

interface AvanceJson {
  estado: string;
  en_vivo: boolean;
  terminado: boolean;
  celdas: { total: number; realizadas: number; faltantes: number; error: number } | null;
  estimado?: { fuente: string; consultas: number; minimo?: boolean }[];
}

const contador = (page: Page) => page.getByRole("region", { name: "Consultas del diagnóstico" });
const barra = (page: Page) => contador(page).getByRole("progressbar", { name: "Consultas realizadas" });
/** El texto principal es el <p> junto al chip; el <p aria-live> sr-only repite el texto anunciado y se excluye. */
const principal = (page: Page) => contador(page).locator("p:not([aria-live])").filter({ hasText: /consultas? realizadas?/ });

test.describe("HU #14806 contador de consultas", () => {
  test("AC1: lote EN_PROCESO → «N de M consultas realizadas · faltan K», barra y desglose; al terminar «Completado con errores»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(300_000);
    const prefijo = prefijoFicticio();
    // Cinco exitosas y una con error definitivo de RUNT: el lote pasa por EN_PROCESO y termina con errores.
    const placas = [...Array.from({ length: 5 }, () => placaFicticia(prefijo, "1")), `${prefijo}${Math.floor(Math.random() * 90 + 10)}8`];
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    const primeraLectura = page.waitForResponse((r) => r.request().method() === "GET" && AVANCE.test(r.url()) && r.ok());
    await sembrarMasivo(page, placas, { nombre: `E2E contador ${Date.now()}` });
    const avance = (await (await primeraLectura).json()) as AvanceJson;

    await test.step("en curso: texto principal coherente con la barra", async () => {
      // El lote recién lanzado está EN_PROCESO; si la simulación ya terminó al llegar, este paso no aplica (se anota).
      if (!avance.en_vivo) {
        test.info().annotations.push({ type: "aviso", description: `El lote ya estaba ${avance.estado} en la primera lectura; no se vio el estado en curso.` });
        return;
      }
      await expect(contador(page)).toBeVisible();
      const texto = ((await principal(page).textContent()) ?? "").trim();
      const m = EN_CURSO.exec(texto);
      expect(m, `texto en curso: «${texto}»`).not.toBeNull();
      const [realizadas, total, faltantes] = [Number(m![1]), Number(m![2]), Number(m![3] ?? m![4])];
      expect(realizadas + faltantes).toBe(total);
      await expect(barra(page)).toHaveAttribute("aria-valuemax", String(total));
      await expect(barra(page)).toHaveAttribute("aria-valuetext", /consultas? realizadas?/);
      await expect(contador(page).getByText(/ en curso · \d+ pendientes?$/)).toBeVisible();
    });

    await test.step("terminado con errores: chip «Completado con errores» y barra al 100 %", async () => {
      const chip = contador(page).getByRole("status", { name: /^Consultas: Completado/ });
      await expect(chip).toBeVisible({ timeout: 240_000 });
      await expect(chip).toHaveAccessibleName("Consultas: Completado con errores");
      await expect(chip).toHaveText("Completado con errores");
      await expect(principal(page)).toHaveText(/^(\d+) de \1 consultas? realizadas? · \d+ con error$/);
      const max = await barra(page).getAttribute("aria-valuemax");
      await expect(barra(page)).toHaveAttribute("aria-valuenow", max!);
      // Al terminar el desglose omite «en curso» y «pendientes».
      await expect(contador(page).getByText(/en curso · \d+ pendientes?$/)).toHaveCount(0);
    });
  });

  test("AC1: lote sin errores → chip «Completado» y «N de N consultas realizadas»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placaFicticia(prefijoFicticio(), "1"), { nombre: `E2E contador ok ${Date.now()}` });
    const chip = contador(page).getByRole("status", { name: /^Consultas: Completado/ });
    await expect(chip).toBeVisible({ timeout: 180_000 });
    await expect(chip).toHaveAccessibleName("Consultas: Completado");
    await expect(principal(page)).toHaveText(/^(\d+) de \1 consultas? realizadas?$/);
  });

  test("AC2: con estimado ANTES_DE_LANZAR, «Estimado de consultas» sigue visible en el tablero", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    const lectura = page.waitForResponse((r) => r.request().method() === "GET" && AVANCE.test(r.url()) && r.ok());
    await sembrarExpress(page, placaFicticia(prefijoFicticio(), "1"), { nombre: `E2E contador estimado ${Date.now()}` });
    const real = (await (await lectura).json()) as AvanceJson;

    if (!real.estimado?.length) {
      // La compañía de E2E_USUARIO no usa ANTES_DE_LANZAR: se inyecta un estimado dentro del contrato para comprobar que el
      // tablero lo pinta junto al contador. Con ANTES_DE_LANZAR real, esta rama no corre y se verifica la respuesta real.
      test.info().annotations.push({ type: "page.route", description: "GET /avance sin `estimado`: se inyecta [{ RUNT, 1 }]" });
      await reescribir<AvanceJson>(page, AVANCE, (a) => ({ ...a, estimado: [{ fuente: "RUNT", consultas: 1, minimo: false }] }));
      await page.reload();
    }
    await expect(page.getByRole("heading", { name: "Estimado de consultas", level: 3 })).toBeVisible();
    await expect(page.getByText("Consultas previstas por fuente según el último análisis del archivo.")).toBeVisible();
  });

  test("error de lectura del avance: conserva el último conteo y ofrece «Reintentar»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    const prefijo = prefijoFicticio();
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    // Un lote que tarda (seis vehículos) para que el sondeo siga vivo cuando se tumba /avance.
    const lectura = page.waitForResponse((r) => r.request().method() === "GET" && AVANCE.test(r.url()) && r.ok());
    await sembrarMasivo(page, Array.from({ length: 6 }, () => placaFicticia(prefijo, "1")), { nombre: `E2E contador error ${Date.now()}` });
    const avance = (await (await lectura).json()) as AvanceJson;
    test.skip(!avance.en_vivo, "El lote terminó antes de poder tumbar el sondeo del avance.");
    await expect(contador(page)).toBeVisible();

    // page.route: GET /avance falla siempre (3 fallos seguidos detienen el sondeo, FALLOS_ANTES_DE_DETENER).
    const fallo = await fallarUnaVez(page, "GET", AVANCE, { status: 503, code: "NO_DISPONIBLE", error: "No disponible." }, { siempre: true });
    const alerta = contador(page).getByText("Se detuvo la actualización del contador");
    await expect(alerta).toBeVisible({ timeout: 30_000 });
    await expect(contador(page).getByText("No se pudo leer el avance de las consultas. Lo que ves es la última lectura.")).toBeVisible();
    // El último conteo sigue a la vista.
    await expect(principal(page)).toHaveText(/consultas? realizadas?/);
    await expect(barra(page)).toBeVisible();

    await fallo.quitar();
    const releida: Promise<Response> = page.waitForResponse((r) => r.request().method() === "GET" && AVANCE.test(r.url()) && r.ok());
    await contador(page).getByRole("button", { name: "Reintentar" }).click();
    await releida;
    await expect(alerta).toHaveCount(0);
  });
});
