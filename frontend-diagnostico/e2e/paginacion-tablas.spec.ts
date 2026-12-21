import { expect, test, type Locator, type Page } from "@playwright/test";
import { registrarPeticiones } from "./ola-ux-comun";
import { APP, CLIENTE, entrar, esperarTerminados, exigirCliente, placaFicticia, prefijoFicticio, sembrarExpress, sembrarMasivo } from "./saneamiento-comun";

/**
 * HU #14807 (F#14801, épica #14776) — paginación en el cliente de las tablas de Diagnóstico que mostraban todas las filas:
 * kit 10/20/30/50, 10 por defecto, resumen «Pág. X de Y». Cambiar de página o de tamaño no navega ni vuelve a pedir la tabla.
 * Fuente: components/comun/PaginacionLocal.tsx (PaginadorLocal + PageNav del kit) y GrillaLote.tsx / RespuestaFuente.tsx.
 *
 * Escrito en la Fase 2 (qa-agent modo E) y SIN ejecutar: QA lo corre después sobre el ambiente.
 *
 * Modo de la API: la suite real con simulación, sin `page.route`. Datos: Masivo de 12 placas ficticias terminadas en 1
 * (consulta exitosa) para el semáforo del tablero; Express de una placa terminada en 6 para el detalle de SIMIT vehículo,
 * que la simulación responde en rojo con 60 comparendos (SimuladorConsultas, escenario '6').
 *
 * Variables: E2E_USUARIO / E2E_CLAVE. Sesión única: `--workers=1` junto a otros archivos.
 *
 * Lista congelada:
 *   - table «Semáforo de consultas del lote» · rowheader (uno por vehículo)
 *   - navigation «Paginación de Semáforo de consultas del lote» · status «Pág. {x} de {y}»
 *   - button «Página siguiente» · «Página anterior» · «Primera página» · «Última página» · «Página {n}»
 *   - combobox «Filas por página de Semáforo de consultas del lote» (opciones 10, 20, 30, 50)
 *   - link «/^Ver detalle de SIMIT vehículo de <placa>/» · table «Comparendos» · navigation «Paginación de Comparendos»
 *   - sessionStorage `flit.filasPorPagina.*` (el tamaño elegido se recuerda en la sesión)
 */

test.describe.configure({ mode: "serial" });

const NOMBRE_GRILLA = "Semáforo de consultas del lote";
const GRILLA_COMPLETA = /\/api\/v1\/diagnostico\/diagnosticos\/[0-9a-f-]{36}\/grilla\?desde=0(&|$)/i;

const grilla = (page: Page) => page.getByRole("table", { name: NOMBRE_GRILLA });
const paginador = (page: Page, nombre: string) => page.getByRole("navigation", { name: `Paginación de ${nombre}` });
const tamano = (page: Page, nombre: string) => page.getByRole("combobox", { name: `Filas por página de ${nombre}` });

async function placasVisibles(tabla: Locator): Promise<string[]> {
  return (await tabla.getByRole("rowheader").allTextContents()).map((t) => t.trim());
}

/** Navegaciones del marco principal desde ahora (cambiar de página no debe provocar ninguna). */
function contarNavegaciones(page: Page) {
  let n = 0;
  page.on("framenavigated", (f) => {
    if (f === page.mainFrame()) n += 1;
  });
  return () => n;
}

test.describe("HU #14807 paginación de tablas", () => {
  test("semáforo del tablero con 12 vehículos: 10 filas, «Pág. 1 de 2», siguiente sin navegar y selector 10/20/30/50", async ({ page }) => {
    exigirCliente();
    test.setTimeout(360_000);
    const prefijo = prefijoFicticio();
    const placas = Array.from({ length: 12 }, () => placaFicticia(prefijo, "1"));
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    const { diagnosticoId } = await sembrarMasivo(page, placas, { nombre: `E2E paginación ${Date.now()}` });
    await esperarTerminados(page, diagnosticoId, placas, 240_000);
    await page.reload();
    await expect(grilla(page)).toBeVisible();

    await test.step("por defecto: 10 filas y «Pág. 1 de 2»", async () => {
      await expect(grilla(page).getByRole("rowheader")).toHaveCount(10);
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("status")).toHaveText("Pág. 1 de 2");
      await expect(tamano(page, NOMBRE_GRILLA)).toHaveValue("10");
      const opciones = (await tamano(page, NOMBRE_GRILLA).locator("option").allTextContents()).map((t) => t.trim());
      expect(opciones).toEqual(["10", "20", "30", "50"]);
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("button", { name: "Página anterior" })).toBeDisabled();
    });

    await test.step("«Página siguiente» cambia las filas sin navegar ni volver a pedir la grilla completa", async () => {
      const antes = await placasVisibles(grilla(page));
      const url = page.url();
      const navegaciones = contarNavegaciones(page);
      const completas = registrarPeticiones(page, GRILLA_COMPLETA);
      await paginador(page, NOMBRE_GRILLA).getByRole("button", { name: "Página siguiente" }).click();
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("status")).toHaveText("Pág. 2 de 2");
      await expect(grilla(page).getByRole("rowheader")).toHaveCount(2);
      const despues = await placasVisibles(grilla(page));
      expect(despues.filter((p) => antes.includes(p))).toEqual([]);
      expect([...antes, ...despues].sort()).toEqual([...placas].sort());
      expect(page.url()).toBe(url);
      expect(navegaciones()).toBe(0);
      expect(completas).toHaveLength(0);
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("button", { name: "Página siguiente" })).toBeDisabled();
      await paginador(page, NOMBRE_GRILLA).getByRole("button", { name: "Página 1", exact: true }).click();
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("status")).toHaveText("Pág. 1 de 2");
    });

    await test.step("tamaño 20: las 12 filas en una página, sin navegar; se recuerda en la sesión", async () => {
      const url = page.url();
      const navegaciones = contarNavegaciones(page);
      await tamano(page, NOMBRE_GRILLA).selectOption("20");
      await expect(grilla(page).getByRole("rowheader")).toHaveCount(12);
      await expect(paginador(page, NOMBRE_GRILLA).getByRole("status")).toHaveText("Pág. 1 de 1");
      expect(page.url()).toBe(url);
      expect(navegaciones()).toBe(0);
      await page.reload();
      await expect(grilla(page)).toBeVisible();
      await expect(tamano(page, NOMBRE_GRILLA)).toHaveValue("20");
      await expect(grilla(page).getByRole("rowheader")).toHaveCount(12);
      for (const n of ["30", "50", "10"]) {
        await tamano(page, NOMBRE_GRILLA).selectOption(n);
        await expect(tamano(page, NOMBRE_GRILLA)).toHaveValue(n);
      }
      await expect(grilla(page).getByRole("rowheader")).toHaveCount(10);
    });
  });

  test("con 10 vehículos o menos no hay paginador", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placaFicticia(prefijoFicticio(), "1"), { nombre: `E2E paginación una ${Date.now()}` });
    await expect(grilla(page).getByRole("rowheader")).toHaveCount(1);
    await expect(paginador(page, NOMBRE_GRILLA)).toHaveCount(0);
    await expect(tamano(page, NOMBRE_GRILLA)).toHaveCount(0);
  });

  test("detalle de SIMIT vehículo con 60 comparendos: 10 por página y «Pág. 1 de 6»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    const placa = `${prefijoFicticio()}${Math.floor(Math.random() * 90 + 10)}6`;
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    await sembrarExpress(page, placa, { nombre: `E2E paginación comparendos ${Date.now()}` });
    const enlace = grilla(page).getByRole("link", { name: new RegExp(`^Ver detalle de SIMIT vehículo de ${placa}`) });
    // El enlace aparece cuando SIMIT vehículo termina; si el Express de este ambiente no lo consulta, no aplica.
    const hay = await enlace.waitFor({ state: "visible", timeout: 90_000 }).then(() => true, () => false);
    test.skip(!hay, "El Express de este ambiente no incluye SIMIT vehículo");
    // El semáforo abre el detalle en otra pestaña (target=_blank); se navega al href en la misma para no abrir otra sesión.
    const href = await enlace.getAttribute("href");
    await page.goto(new URL(href!, APP).href);

    const comparendos = page.getByRole("table", { name: "Comparendos" });
    await expect(comparendos).toBeVisible();
    await expect(comparendos.locator("tbody tr")).toHaveCount(10);
    await expect(paginador(page, "Comparendos").getByRole("status")).toHaveText("Pág. 1 de 6");
    const url = page.url();
    const primera = await comparendos.locator("tbody tr").first().textContent();
    await paginador(page, "Comparendos").getByRole("button", { name: "Última página" }).click();
    await expect(paginador(page, "Comparendos").getByRole("status")).toHaveText("Pág. 6 de 6");
    await expect(comparendos.locator("tbody tr")).toHaveCount(10);
    expect(await comparendos.locator("tbody tr").first().textContent()).not.toBe(primera);
    expect(page.url()).toBe(url);
    await tamano(page, "Comparendos").selectOption("50");
    await expect(paginador(page, "Comparendos").getByRole("status")).toHaveText("Pág. 1 de 2"); // cambiar el tamaño vuelve a la página 1
  });
});
