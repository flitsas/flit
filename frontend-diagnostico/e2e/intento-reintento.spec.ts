import { expect, test, type Page } from "@playwright/test";
import { reescribir } from "./ola-ux-comun";
import { CLIENTE, entrar, exigirCliente, placaFicticia, prefijoFicticio, sembrarExpress } from "./saneamiento-comun";

/**
 * La grilla no muestra el número de intento aunque la API mande `intento` e `intentos_max` (spec tabla de diagnósticos).
 * Fuente: components/tablero/CeldaSemaforo.tsx.
 *
 * Modo de la API: la suite real. `page.route` mete `intento`/`intentos_max` en la respuesta para comprobar que no se pintan.
 *
 * Variables: E2E_USUARIO / E2E_CLAVE. Sesión única: `--workers=1` junto a otros archivos.
 *
 * Lista congelada:
 *   - table «Semáforo de consultas del lote» · rowheader «<placa>»
 *   - ausencia de `[data-intento]` y del texto «Intento n/N»
 *   - nombre accesible del círculo sin «en reintento»
 */

test.describe.configure({ mode: "serial" });

const GRILLA = /\/api\/v1\/diagnostico\/diagnosticos\/[0-9a-f-]{36}\/grilla\?/i;

interface CeldaJson {
  estado: string;
  intento?: number;
  intentos_max?: number;
  [k: string]: unknown;
}
interface GrillaJson {
  vehiculos: { placa: string | null; identificador: string; celdas: CeldaJson[]; [k: string]: unknown }[];
  [k: string]: unknown;
}

const grilla = (page: Page) => page.getByRole("table", { name: "Semáforo de consultas del lote" });
const fila = (page: Page, placa: string) => grilla(page).getByRole("row").filter({ has: page.getByRole("rowheader", { name: new RegExp(placa) }) });
const rotulos = (page: Page, placa: string) => fila(page, placa).locator("[data-intento]");

test.describe("la grilla no muestra el número de intento", () => {
  test("una consulta en curso no pinta «Intento n/N» ni lo anuncia", async ({ page }) => {
    exigirCliente();
    test.setTimeout(180_000);
    const placa = placaFicticia(prefijoFicticio(), "7");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placa, { nombre: `E2E intento ${Date.now()}` });
    await expect(fila(page, placa)).toBeVisible();
    await expect(rotulos(page, placa)).toHaveCount(0);
    await expect(fila(page, placa).getByText(/^Intento \d+\/\d+$/)).toHaveCount(0);
    const nombres = await fila(page, placa).locator("a[aria-label]").evaluateAll((nodos) => nodos.map((n) => n.getAttribute("aria-label") ?? ""));
    expect(nombres.join(" ")).not.toContain("en reintento");
  });

  test("celda PENDIENTE con intento 2 de 3 en la respuesta sigue sin rótulo", async ({ page }) => {
    exigirCliente();
    test.setTimeout(180_000);
    const placa = placaFicticia(prefijoFicticio(), "7");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    // page.route: cada celda PENDIENTE o EN_CURSO de la respuesta real sale con intento 2 de 3.
    await reescribir<GrillaJson>(page, GRILLA, (g) => ({
      ...g,
      vehiculos: g.vehiculos.map((v) => ({
        ...v,
        celdas: v.celdas.map((c) => (c.estado === "PENDIENTE" || c.estado === "EN_CURSO" ? { ...c, intento: 2, intentos_max: 3 } : c)),
      })),
    }));
    await sembrarExpress(page, placa, { nombre: `E2E intento contrato ${Date.now()}` });
    await expect(fila(page, placa)).toBeVisible();
    await expect(rotulos(page, placa)).toHaveCount(0);
    await expect(fila(page, placa).getByText("Intento 2/3")).toHaveCount(0);
  });

  test("celda terminada (COMPLETADO / ERROR / NA) con intento en la respuesta → sin rótulo", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    const placa = placaFicticia(prefijoFicticio(), "1");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placa, { nombre: `E2E intento falso ${Date.now()}` });
    // Espera a que la fila termine (sin celdas pendientes ni en curso).
    await expect(fila(page, placa).locator('[data-estado="PENDIENTE"], [data-estado="EN_CURSO"]')).toHaveCount(0, { timeout: 180_000 });

    // page.route: un backend anterior que mandara intento en celdas terminadas no debe pintar un intento falso.
    await reescribir<GrillaJson>(page, GRILLA, (g) => ({
      ...g,
      vehiculos: g.vehiculos.map((v) => ({ ...v, celdas: v.celdas.map((c) => ({ ...c, intento: 3, intentos_max: 3 })) })),
    }));
    await page.reload();
    await expect(fila(page, placa)).toBeVisible();
    await expect(rotulos(page, placa)).toHaveCount(0);
    await expect(fila(page, placa).getByText(/^Intento \d+\/\d+$/)).toHaveCount(0);
  });
});
