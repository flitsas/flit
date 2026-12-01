import { expect, test, type Page } from "@playwright/test";
import { abrirAcciones, bandera, celdaDictamen, reescribir } from "./ola-ux-comun";
import {
  CLIENTE,
  entrar,
  esperarTerminados,
  exigirCliente,
  idVehiculo,
  leerGrilla,
  placaFicticia,
  prefijoFicticio,
  retener,
  sembrarExpress,
} from "./saneamiento-comun";

/**
 * HU #14811 (FE) / #14810 (BE) — F#14803, épica #14776: al marcar «Sanear» se reconsultan las fuentes con novedad y la fila
 * muestra el resultado en la columna Dictamen, debajo de la etiqueta del saneamiento: «Reconsulta: Reconsultando…» y luego
 * «Saneado», «No saneado» o «No se pudo confirmar» (nunca «Saneado» si no se confirmó). El semáforo no cambia y la página no
 * se recarga. Literales: .claude/state/epica-14776/f14803-spec-ui.md §3 y lib/saneamiento/estados.ts.
 *
 * Escrito en la Fase 2 (qa-agent modo E) y SIN ejecutar: QA lo corre después sobre el ambiente.
 *
 * Modo de la API: la suite real con simulación. La placa termina en 2: SIMIT en rojo con 2 comparendos (elegible para
 * saneamiento). La reconsulta real vuelve a consultar SIMIT a la simulación, que es determinista, así que el resultado real
 * esperado es «No saneado» (o «No se pudo confirmar» si el ambiente responde desde caché); el test real acepta los tres
 * finales. `page.route` se usa para:
 *   - retener las lecturas de la grilla tras el PUT, para ver «Reconsultando…» antes de que el sondeo traiga el final;
 *   - variar la respuesta real de la grilla dentro del contrato f14803 v2 (`saneamiento.reconsulta`) y pintar de forma
 *     determinista SANEADO, NO_CONFIRMADO con motivo común y EN_CURSO vencido (reloj del FE), que la simulación no produce.
 *
 * Variables: E2E_USUARIO / E2E_CLAVE (compañía con saneamiento.solicitar). Sesión única: `--workers=1` junto a otros archivos.
 *
 * Lista congelada:
 *   - table «Semáforo de consultas del lote» · td[data-columna="dictamen"] · atributo data-estado de las celdas
 *   - button «Acciones de la placa <placa>» · menuitem «Solicitar saneamiento de la placa <placa>» /
 *     «Quitar solicitud de saneamiento de la placa <placa>» (descripción «Si quitas la solicitud, se cancela la reconsulta en curso.»)
 *   - group «Reconsulta: Reconsultando…» · «Reconsulta: Saneado» · «Reconsulta: No saneado» ·
 *     «Reconsulta: No se pudo confirmar[, <motivo corto>]» · texto «Reconsulta:» · «Puede tardar unos minutos.»
 *   - tooltip con «SIMIT del vehículo: <estado>[ — <detalle del motivo>]»
 *   - región viva de la pantalla: «Reconsulta de la placa <placa>: <chip>.»
 */

test.describe.configure({ mode: "serial" });

const GRILLA = /\/api\/v1\/diagnostico\/diagnosticos\/[0-9a-f-]{36}\/grilla\?/i;
const FINAL = /^Reconsulta: (Saneado|No saneado|No se pudo confirmar)/;

type EstadoReconsulta = "EN_CURSO" | "SANEADO" | "NO_SANEADO" | "NO_CONFIRMADO";
interface ReconsultaJson {
  estado: EstadoReconsulta;
  iniciada_en: string;
  vence_en: string;
  terminada_en?: string | null;
  fuentes: { fuente: string; celda: string; estado: EstadoReconsulta; motivo: string | null }[];
}
interface GrillaJson {
  vehiculos: { id: string; saneamiento?: { reconsulta?: ReconsultaJson | null; [k: string]: unknown } | null; [k: string]: unknown }[];
  [k: string]: unknown;
}

const reconsulta = (page: Page, placa: string) => celdaDictamen(page, placa).getByRole("group", { name: /^Reconsulta: / });

/** Estados del semáforo de la fila (para comprobar que la reconsulta no los cambia). */
async function semaforoDeFila(page: Page, placa: string): Promise<string[]> {
  return page
    .getByRole("table", { name: "Semáforo de consultas del lote" })
    .getByRole("row")
    .filter({ has: page.getByRole("rowheader", { name: new RegExp(placa) }) })
    .locator("[data-celda]")
    .evaluateAll((celdas) => celdas.map((c) => `${c.getAttribute("data-fuente")}=${c.getAttribute("data-estado")}`));
}

/** Lote Express de una placa terminada en 2, ya terminado y con `saneamiento` en la grilla; devuelve ids. */
async function prepararLote(page: Page) {
  const placa = placaFicticia(prefijoFicticio(), "2");
  await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
  const { diagnosticoId } = await sembrarExpress(page, placa, { nombre: `E2E reconsulta ${Date.now()}` });
  await esperarTerminados(page, diagnosticoId, [placa], 180_000);
  const vid = await idVehiculo(page, diagnosticoId, placa);
  await page.reload();
  test.skip((await leerGrilla(page, diagnosticoId)).vehiculos.every((v) => v.saneamiento === undefined), "El backend no expone `saneamiento` en la grilla");
  return { placa, diagnosticoId, vid };
}

/** Reescribe la reconsulta del vehículo `vid` en cada lectura real de la grilla (contrato f14803 v2). */
function conReconsulta(page: Page, vid: string, r: ReconsultaJson) {
  return reescribir<GrillaJson>(page, GRILLA, (g) => ({
    ...g,
    vehiculos: g.vehiculos.map((v) =>
      // La etiqueta de la reconsulta solo se pinta con un saneamiento activo: la fila queda SOLICITADO (como tras marcar).
      v.id === vid ? { ...v, saneamiento: { ...(v.saneamiento ?? {}), estado: "SOLICITADO", elegible: false, motivo_no_elegible: "YA_SOLICITADO", reconsulta: r } } : v,
    ),
  }));
}

const enMinutos = (m: number) => new Date(Date.now() + m * 60_000).toISOString();

test.describe("HU #14811 reconsulta al marcar saneamiento", () => {
  test("AC1 (real): marcar «Sanear» → «Reconsulta: Reconsultando…» → resultado final, sin recargar ni cambiar el semáforo", async ({ page }) => {
    exigirCliente();
    test.setTimeout(420_000);
    const { placa, diagnosticoId, vid } = await prepararLote(page);
    const semaforoAntes = await semaforoDeFila(page, placa);
    const url = page.url();
    let navegaciones = 0;
    page.on("framenavigated", (f) => {
      if (f === page.mainFrame()) navegaciones += 1;
    });

    // page.route: retiene las lecturas de la grilla para que el sondeo no adelante el final antes de ver «Reconsultando…».
    const retencion = await retener(page, GRILLA);
    await abrirAcciones(page, placa);
    await expect(bandera(page, placa)).toHaveAccessibleName(`Solicitar saneamiento de la placa ${placa}`);
    const put = page.waitForResponse(
      (r) => r.request().method() === "PUT" && new URL(r.url()).pathname.endsWith(`/diagnosticos/${diagnosticoId}/vehiculos/${vid}/saneamiento`),
    );
    await bandera(page, placa).click();
    const respuesta = await put;
    expect([200, 201]).toContain(respuesta.status());
    const cuerpo = (await respuesta.json()) as { reconsulta?: ReconsultaJson | null };
    if (!cuerpo.reconsulta) {
      await retencion.soltar();
      test.skip(true, "El PUT no trajo reconsulta (sin fuentes con novedad o límite alcanzado): no hay nada que pintar");
    }

    await test.step("EN_CURSO: chip «Reconsultando…» con «Puede tardar unos minutos.» y aviso de cancelación", async () => {
      expect(cuerpo.reconsulta!.estado).toBe("EN_CURSO");
      await expect(reconsulta(page, placa)).toHaveAccessibleName("Reconsulta: Reconsultando…");
      await expect(reconsulta(page, placa)).toContainText("Reconsulta:");
      await expect(reconsulta(page, placa)).toContainText("Reconsultando…");
      await expect(reconsulta(page, placa)).toContainText("Puede tardar unos minutos.");
      await abrirAcciones(page, placa);
      await expect(bandera(page, placa)).toHaveAccessibleName(`Quitar solicitud de saneamiento de la placa ${placa}`);
      await expect(bandera(page, placa)).toHaveAccessibleDescription(/Si quitas la solicitud, se cancela la reconsulta en curso\./);
      await page.keyboard.press("Escape");
    });

    await test.step("final: Saneado / No saneado / No se pudo confirmar, anunciado una vez y sin tocar el semáforo", async () => {
      await retencion.soltar();
      await expect(reconsulta(page, placa)).toHaveAccessibleName(FINAL, { timeout: 300_000 });
      const nombre = (await reconsulta(page, placa).getAttribute("aria-label")) ?? "";
      const chip = FINAL.exec(nombre)![1];
      await expect(page.getByText(`Reconsulta de la placa ${placa}: ${chip}.`)).toBeAttached();
      expect(await semaforoDeFila(page, placa)).toEqual(semaforoAntes);
      expect(page.url()).toBe(url);
      expect(navegaciones).toBe(0);
    });
  });

  test("AC1 (contrato): SANEADO → «Reconsulta: Saneado» con el detalle por fuente en el tooltip", async ({ page }) => {
    exigirCliente();
    test.setTimeout(300_000);
    const { placa, vid } = await prepararLote(page);
    // page.route: la simulación no sanea la deuda; se pinta SANEADO con la forma del contrato.
    await conReconsulta(page, vid, {
      estado: "SANEADO",
      iniciada_en: enMinutos(-2),
      vence_en: enMinutos(13),
      terminada_en: enMinutos(-1),
      fuentes: [{ fuente: "SIMIT_VEHICULO", celda: "SIMIT_VEHICULO", estado: "SANEADO", motivo: null }],
    });
    await page.reload();
    await expect(reconsulta(page, placa)).toHaveAccessibleName("Reconsulta: Saneado");
    await reconsulta(page, placa).focus();
    await expect(page.getByRole("tooltip")).toContainText("SIMIT del vehículo: Saneado");
  });

  test("AC2 (contrato): NO_CONFIRMADO → «No se pudo confirmar» con motivo común, nunca «Saneado»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(300_000);
    const { placa, vid } = await prepararLote(page);
    // page.route: fuente sin respuesta tras los reintentos (REINTENTOS_AGOTADOS), que la simulación no produce aquí.
    await conReconsulta(page, vid, {
      estado: "NO_CONFIRMADO",
      iniciada_en: enMinutos(-5),
      vence_en: enMinutos(10),
      terminada_en: enMinutos(-1),
      fuentes: [{ fuente: "SIMIT_VEHICULO", celda: "SIMIT_VEHICULO", estado: "NO_CONFIRMADO", motivo: "REINTENTOS_AGOTADOS" }],
    });
    await page.reload();
    await expect(reconsulta(page, placa)).toHaveAccessibleName("Reconsulta: No se pudo confirmar, Sin respuesta");
    await expect(reconsulta(page, placa)).toContainText("Sin respuesta");
    await reconsulta(page, placa).focus();
    await expect(page.getByRole("tooltip")).toContainText(
      "SIMIT del vehículo: No se pudo confirmar — La fuente no respondió después de varios intentos.",
    );
  });

  test("AC2 (reloj del FE): EN_CURSO vencido → «No se pudo confirmar», «Tiempo agotado»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(300_000);
    const { placa, vid } = await prepararLote(page);
    // page.route: una reconsulta EN_CURSO cuyo `vence_en` ya pasó; el FE la pinta vencida sin esperar otro sondeo.
    await conReconsulta(page, vid, {
      estado: "EN_CURSO",
      iniciada_en: enMinutos(-20),
      vence_en: enMinutos(-5),
      terminada_en: null,
      fuentes: [{ fuente: "SIMIT_VEHICULO", celda: "SIMIT_VEHICULO", estado: "EN_CURSO", motivo: null }],
    });
    await page.reload();
    await expect(reconsulta(page, placa)).toHaveAccessibleName("Reconsulta: No se pudo confirmar, Tiempo agotado");
    await expect(reconsulta(page, placa)).not.toContainText("Reconsultando…");
  });

  test("sin reconsulta (null) no se pinta nada", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    const { placa } = await prepararLote(page);
    await expect(celdaDictamen(page, placa)).toBeVisible();
    await expect(reconsulta(page, placa)).toHaveCount(0);
    await expect(celdaDictamen(page, placa).getByText("Reconsulta:")).toHaveCount(0);
  });
});
