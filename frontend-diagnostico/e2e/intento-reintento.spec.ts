import { expect, test, type Page } from "@playwright/test";
import { reescribir } from "./ola-ux-comun";
import { CLIENTE, entrar, exigirCliente, placaFicticia, prefijoFicticio, sembrarExpress } from "./saneamiento-comun";

/**
 * HU #14809 (F#14802, épica #14776) — la celda en reintento automático muestra «Intento n/N»; un error definitivo, una celda
 * terminada o un 400 no muestran un intento falso. Backend: HU #14808 (`intento` e `intentos_max` en la celda de la grilla, solo
 * en PENDIENTE o EN_CURSO con `intentos_auto > 0`). Fuente: components/tablero/CeldaSemaforo.tsx (`intentoDe`).
 *
 * Escrito en la Fase 2 (qa-agent modo E) y SIN ejecutar: QA lo corre después sobre el ambiente.
 *
 * Escenario real: la simulación de core-consultas responde «tiempo agotado» a los identificadores terminados en 7
 * (SimuladorConsultas: `intempo-error-timeout.json` en RUNT, `TiempoAgotado()` en las demás). El tiempo agotado es transitorio
 * (`ResultadoRunt.EsTransitorio`: Timeout/Red/Http5xx/LimiteProveedor), así que core-diagnostico lo reintenta y la celda
 * vuelve a PENDIENTE con `intentos_auto` > 0 entre intentos. La ventana visible depende de la política de reintentos
 * (MaxReintentos y espera entre intentos del ambiente): el test sondea cada 500 ms hasta 150 s.
 *
 * Modo de la API: la suite real. `page.route` solo en el segundo y tercer test, para variar la respuesta real de la grilla
 * dentro del contrato (poner `intento`/`intentos_max` en una celda pendiente, o en una celda terminada, como lo haría un
 * backend anterior) y así comprobar el rótulo y su ausencia de forma determinista.
 *
 * Variables: E2E_USUARIO / E2E_CLAVE. Sesión única: `--workers=1` junto a otros archivos.
 *
 * Lista congelada:
 *   - table «Semáforo de consultas del lote» · rowheader «<placa>»
 *   - atributo `data-intento` (rótulo visible «Intento {n}/{N}», aria-hidden)
 *   - nombre accesible del chip de la celda con el sufijo «, en reintento: intento {n} de {N}»
 *   - atributo `data-estado` de la celda (PENDIENTE / EN_CURSO / ERROR / COMPLETADO / NA)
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

test.describe("HU #14809 intento de reintento en la celda", () => {
  test("AC1 (real): una consulta con tiempo agotado muestra «Intento n/N» mientras se reintenta", async ({ page }) => {
    exigirCliente();
    test.setTimeout(300_000);
    const placa = placaFicticia(prefijoFicticio(), "7");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placa, { nombre: `E2E intento ${Date.now()}` });
    await expect(fila(page, placa)).toBeVisible();

    const rotulo = rotulos(page, placa).first();
    await expect(rotulo).toBeVisible({ timeout: 150_000 });
    // Una sola foto del DOM de la celda: el sondeo de 3 s puede avanzar el intento entre dos lecturas sucesivas.
    const foto = await rotulo.evaluate((r) => {
      const celda = r.closest("[data-estado]");
      return {
        texto: (r.textContent ?? "").trim(),
        dato: r.getAttribute("data-intento"),
        oculto: r.getAttribute("aria-hidden"),
        estado: celda?.getAttribute("data-estado") ?? null,
        // Pendiente no tiene enlace de detalle: el nombre va como texto sr-only del chip enfocable (o en el aria-label del enlace).
        nombre: `${celda?.textContent ?? ""} ${[...(celda?.querySelectorAll("a[aria-label]") ?? [])].map((a) => a.getAttribute("aria-label")).join(" ")}`,
      };
    });
    const m = /^Intento (\d+)\/(\d+)$/.exec(foto.texto);
    expect(m, `rótulo «${foto.texto}»`).not.toBeNull();
    const [n, max] = [Number(m![1]), Number(m![2])];
    expect(n).toBeGreaterThanOrEqual(1);
    expect(n).toBeLessThanOrEqual(max);
    expect(max).toBeLessThanOrEqual(3);
    expect(foto.oculto).toBe("true");
    expect(foto.dato).toBe(String(n));
    expect(foto.estado).toMatch(/^(PENDIENTE|EN_CURSO)$/);
    // El intento va en el nombre accesible del chip (el rótulo visible está oculto a lectores para no anunciarse dos veces).
    expect(foto.nombre).toContain(`, en reintento: intento ${n} de ${max}`);

    // Agotados los reintentos la celda queda en ERROR: el rótulo desaparece (sin intento falso en el error definitivo).
    await expect(rotulos(page, placa)).toHaveCount(0, { timeout: 150_000 });
  });

  test("AC1 (contrato): celda PENDIENTE con intento 2 de 3 → «Intento 2/3»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(180_000);
    const placa = placaFicticia(prefijoFicticio(), "7");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    // page.route: cada celda PENDIENTE o EN_CURSO de la respuesta real sale con intento 2 de 3 (forma del contrato #14808).
    await reescribir<GrillaJson>(page, GRILLA, (g) => ({
      ...g,
      vehiculos: g.vehiculos.map((v) => ({
        ...v,
        celdas: v.celdas.map((c) => (c.estado === "PENDIENTE" || c.estado === "EN_CURSO" ? { ...c, intento: 2, intentos_max: 3 } : c)),
      })),
    }));
    await sembrarExpress(page, placa, { nombre: `E2E intento contrato ${Date.now()}` });
    await expect(rotulos(page, placa).first()).toHaveText("Intento 2/3");
  });

  test("AC2: celda terminada (COMPLETADO / ERROR / NA) con intento en la respuesta → sin rótulo", async ({ page }) => {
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
