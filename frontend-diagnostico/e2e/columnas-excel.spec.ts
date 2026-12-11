import { expect, test, type Locator, type Page, type Request } from "@playwright/test";
import { registrarPeticiones } from "./ola-ux-comun";
import { APP, CLIENTE, entrar, esperarTerminados, exigirCliente, fallarUnaVez, placaFicticia, prefijoFicticio, sembrarExpress } from "./saneamiento-comun";

/**
 * HU #14814 (FE) / #14812 (preferencia) / #14813 (nombre y columnas) — F#14804, épica #14776: «Excel del lote» abre el
 * selector «Columnas del Excel»; la selección se guarda por usuario al descargar y el siguiente diagnóstico abre con ella;
 * sin ninguna columna no deja descargar; el archivo lleva el nombre del diagnóstico. Literales: .claude/state/epica-14776/
 * f14804-spec-ui.md §2–§4 y components/reportes/DialogoColumnasExcel.tsx · DescargasLote.tsx.
 *
 * Escrito en la Fase 2 (qa-agent modo E) y SIN ejecutar: QA lo corre después sobre el ambiente.
 *
 * Modo de la API: la suite real con simulación (Express de placas ficticias terminadas en 1). `page.route` solo para los
 * estados de error: PUT /preferencias/excel-columnas en 500 (la descarga sigue y queda «Guardar de nuevo») y GET en 500
 * («No se cargaron tus columnas»; la descarga va sin `columnas`). Cada uso lo dice el test.
 *
 * Estado compartido: la preferencia es POR USUARIO (E2E_USUARIO) y persiste entre corridas. El último test la deja otra vez en
 * «todas» para no afectar a evidencias.spec.ts (que de todos modos pulsa «Restablecer» si hace falta). Los tests van en serie
 * y comparten los dos lotes del primero.
 *
 * Variables: E2E_USUARIO / E2E_CLAVE (compañía con diagnosticos.crear, diagnosticos.ver y reportes.descargar). Sesión única:
 * `--workers=1` junto a otros archivos.
 *
 * Lista congelada:
 *   - region «Descargas del lote» · button «Excel del lote» (aria-haspopup=dialog)
 *   - dialog «Columnas del Excel» · descripción «Elige las columnas de la hoja «Vehículos». Las hojas «Diagnóstico» y «Consultas» salen completas.»
 *   - checkbox «Todas las columnas» · data-testid «contador-columnas» («{N} de {M} columnas»)
 *   - «Aún no has guardado una selección: vienen todas marcadas.» · «Selección guardada el {dd/mm/aaaa hh:mm}.»
 *   - group «<titulo del grupo>» (fieldset) con checkbox «<titulo del grupo>» (tri-estado) y una casilla por columna
 *   - button «Restablecer» · «Cancelar» · «Descargar Excel» (aria-disabled sin columnas)
 *   - aviso «Selecciona al menos una columna para descargar el Excel.»
 *   - aviso «No se guardó tu selección de columnas» · button «Guardar de nuevo»
 *   - aviso «No se cargaron tus columnas» · «Puedes reintentar o descargar con tu selección guardada.» · button «Reintentar»
 */

test.describe.configure({ mode: "serial" });

const PREFERENCIA = /\/api\/v1\/diagnostico\/preferencias\/excel-columnas(\?|$)/;
const AVISO_SIN_COLUMNAS = "Selecciona al menos una columna para descargar el Excel.";

interface Preferencia {
  guardada: boolean;
  columnas: string[];
  actualizada_en: string | null;
  catalogo: { grupo: string; titulo: string; columnas: { codigo: string; titulo: string }[] }[];
}

/** Lotes del primer test, reutilizados por los siguientes (modo serie). */
const lotes: { id: string; nombre: string }[] = [];

const dialogo = (page: Page) => page.getByRole("dialog", { name: "Columnas del Excel" });
const botonExcel = (page: Page) => page.getByRole("region", { name: "Descargas del lote" }).getByRole("button", { name: "Excel del lote" });
const contador = (page: Page) => dialogo(page).getByTestId("contador-columnas");
const descargarExcel = (page: Page) => dialogo(page).getByRole("button", { name: "Descargar Excel" });
const esExcel = (r: Request) => r.method() === "GET" && new URL(r.url()).pathname.endsWith("/excel");
const esPut = (r: Request) => r.method() === "PUT" && PREFERENCIA.test(r.url());

/** Abre el selector y devuelve la preferencia que leyó (GET real). */
async function abrirSelector(page: Page): Promise<Preferencia> {
  const lectura = page.waitForResponse((r) => r.request().method() === "GET" && PREFERENCIA.test(r.url()));
  await expect(botonExcel(page)).toHaveAttribute("aria-haspopup", "dialog");
  await botonExcel(page).click();
  await expect(dialogo(page)).toBeVisible();
  const respuesta = await lectura;
  await expect(dialogo(page).getByRole("checkbox", { name: "Todas las columnas" })).toBeVisible();
  return (await respuesta.json()) as Preferencia;
}

async function esMixto(casilla: Locator): Promise<boolean> {
  return casilla.evaluate((n) => (n as HTMLInputElement).indeterminate);
}

/** Lanza un Express de una placa terminada en 1 y espera a que termine (el Excel exige vehículos terminados). */
async function nuevoLote(page: Page, sufijo: string) {
  const placa = placaFicticia(prefijoFicticio(), "1");
  // Con tildes para ejercer `filename*` (HU #14813); sin caracteres que la normalización reemplace.
  const nombre = `E2E columnas ${sufijo} Peñalosa ${Date.now()}`;
  const { diagnosticoId } = await sembrarExpress(page, placa, { nombre });
  await esperarTerminados(page, diagnosticoId, [placa], 180_000);
  await page.reload();
  await expect(botonExcel(page)).toBeVisible();
  return { id: diagnosticoId, nombre };
}

test.describe("HU #14814 selector de columnas del Excel", () => {
  test("quitar columnas, aviso sin columnas, descargar un subconjunto con el nombre del diagnóstico y reabrir en otro lote con la misma selección", async ({ page }) => {
    exigirCliente();
    test.setTimeout(600_000);
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!);
    const loteA = await nuevoLote(page, "A");
    lotes.push(loteA);

    const pref = await abrirSelector(page);
    const fijas = pref.catalogo.find((g) => g.grupo === "FIJAS");
    expect(fijas, "el catálogo trae el grupo FIJAS").toBeTruthy();
    const grupoFijas = dialogo(page).getByRole("group", { name: fijas!.titulo, exact: true });
    const casillaFijas = grupoFijas.getByRole("checkbox", { name: fijas!.titulo, exact: true });
    let total = 0;
    let quitada = { codigo: "", titulo: "" };

    await test.step("estado inicial (vacío o lleno) y contador «N de M columnas»", async () => {
      await expect(dialogo(page)).toContainText("Elige las columnas de la hoja «Vehículos». Las hojas «Diagnóstico» y «Consultas» salen completas.");
      if (!pref.guardada) {
        await expect(dialogo(page).getByText("Aún no has guardado una selección: vienen todas marcadas.")).toBeVisible();
        await expect(dialogo(page).getByRole("checkbox", { name: "Todas las columnas" })).toBeChecked();
        await expect(dialogo(page).getByRole("button", { name: "Restablecer" })).toHaveAttribute("aria-disabled", "true");
      } else {
        test.info().annotations.push({ type: "aviso", description: "E2E_USUARIO ya tenía preferencia guardada: no se ve el estado vacío" });
        await expect(dialogo(page).getByText(/^Selección guardada el \d{2}\/\d{2}\/\d{4} \d{2}:\d{2}\.$/)).toBeVisible();
      }
      const m = /^(\d+) de (\d+) columnas$/.exec(((await contador(page).textContent()) ?? "").trim());
      expect(m).not.toBeNull();
      total = Number(m![2]);
      expect(total).toBeGreaterThan(fijas!.columnas.length);
      // El orden de grupos es el del catálogo: «Datos del vehículo» (FIJAS) primero.
      await expect(dialogo(page).getByRole("group").first()).toHaveAccessibleName(fijas!.titulo);
    });

    await test.step("AC2: sin ninguna columna marcada, aviso y «Descargar Excel» bloqueado", async () => {
      const todas = dialogo(page).getByRole("checkbox", { name: "Todas las columnas" });
      // Si viene mixta o vacía la primera pulsación marca todas; se pulsa hasta dejarla vacía.
      if (!(await todas.isChecked())) await todas.click();
      await todas.click();
      await expect(contador(page)).toHaveText(`0 de ${total} columnas`);
      await expect(dialogo(page).getByText(AVISO_SIN_COLUMNAS)).toBeVisible();
      await expect(descargarExcel(page)).toHaveAttribute("aria-disabled", "true");
      await expect(descargarExcel(page)).toHaveAccessibleDescription(AVISO_SIN_COLUMNAS);
      const excel = registrarPeticiones(page, /\/excel(\?|$)/);
      await descargarExcel(page).click();
      await page.waitForTimeout(500);
      expect(excel, "sin columnas no se pide el Excel").toHaveLength(0);
      await expect(dialogo(page)).toBeVisible();
    });

    await test.step("marcar el grupo «Datos del vehículo» y quitar una de sus columnas: el grupo queda mixto", async () => {
      await casillaFijas.click();
      await expect(dialogo(page).getByText(AVISO_SIN_COLUMNAS)).toHaveCount(0);
      await expect(contador(page)).toHaveText(`${fijas!.columnas.length} de ${total} columnas`);
      quitada = fijas!.columnas[fijas!.columnas.length - 1];
      await grupoFijas.getByRole("listitem").last().getByRole("checkbox").click();
      await expect(grupoFijas.getByRole("listitem").last().getByRole("checkbox")).not.toBeChecked();
      await expect(contador(page)).toHaveText(`${fijas!.columnas.length - 1} de ${total} columnas`);
      expect(await esMixto(casillaFijas)).toBe(true);
      expect(await esMixto(dialogo(page).getByRole("checkbox", { name: "Todas las columnas" }))).toBe(true);
    });

    await test.step("AC1 #14813/#14814: descarga con el subconjunto, guarda la selección y nombra el archivo como el diagnóstico", async () => {
      const esperadas = fijas!.columnas.map((c) => c.codigo).filter((c) => c !== quitada.codigo);
      // Grupos que el diálogo muestra (nombre del fieldset por aria-labelledby): FIJAS, las fuentes del lote y SIN_FUENTE.
      const titulosMostrados = await dialogo(page)
        .locator("fieldset")
        .evaluateAll((fs) => fs.map((f) => document.getElementById(f.getAttribute("aria-labelledby") ?? "")?.textContent?.trim() ?? ""));
      const mostradasNoFijas = new Set(
        pref.catalogo.filter((g) => g.grupo !== "FIJAS" && titulosMostrados.includes(g.titulo)).flatMap((g) => g.columnas.map((c) => c.codigo)),
      );
      const [put, peticion, descarga] = await Promise.all([
        page.waitForRequest(esPut),
        page.waitForRequest(esExcel),
        page.waitForEvent("download"),
        descargarExcel(page).click(),
      ]);
      const cuerpo = put.postDataJSON() as { columnas: string[] };
      expect(cuerpo.columnas).toEqual(expect.arrayContaining(esperadas));
      expect(cuerpo.columnas).not.toContain(quitada.codigo);
      // Las columnas mostradas fuera de FIJAS quedaron desmarcadas; las de fuentes que este lote no consulta se conservan como se
      // leyeron (contrato F#14804 §2), así que pueden ir en el PUT.
      expect(cuerpo.columnas.filter((c) => mostradasNoFijas.has(c))).toEqual([]);
      const ocultas = pref.catalogo.flatMap((g) => g.columnas.map((c) => c.codigo)).filter((c) => !mostradasNoFijas.has(c) && !fijas!.columnas.some((f) => f.codigo === c));
      expect(cuerpo.columnas.filter((c) => ocultas.includes(c)).sort()).toEqual(pref.columnas.filter((c) => ocultas.includes(c)).sort());
      // La descarga siempre manda las visibles marcadas, explícitas y en orden de catálogo.
      const columnas = new URL(peticion.url()).searchParams.get("columnas");
      expect(columnas?.split(",")).toEqual(esperadas);
      const respuesta = await peticion.response();
      expect(respuesta?.status()).toBe(200);
      expect(respuesta?.headers()["content-type"]).toContain("spreadsheetml");
      expect(descarga.suggestedFilename()).toBe(`${loteA.nombre}.xlsx`);
      await expect(dialogo(page)).toHaveCount(0);
      await expect(botonExcel(page)).toBeFocused();
      await expect(page.getByText("No se guardó tu selección de columnas")).toHaveCount(0);
    });

    await test.step("AC #14812: en otro diagnóstico el selector abre con la misma selección", async () => {
      const loteB = await nuevoLote(page, "B");
      lotes.push(loteB);
      const prefB = await abrirSelector(page);
      expect(prefB.guardada).toBe(true);
      expect(prefB.columnas).not.toContain(quitada.codigo);
      await expect(dialogo(page).getByText(/^Selección guardada el \d{2}\/\d{2}\/\d{4} \d{2}:\d{2}\.$/)).toBeVisible();
      await expect(contador(page)).toHaveText(`${fijas!.columnas.length - 1} de ${total} columnas`);
      const grupoB = dialogo(page).getByRole("group", { name: fijas!.titulo, exact: true });
      await expect(grupoB.getByRole("checkbox", { name: quitada.titulo, exact: true })).not.toBeChecked();
      expect(await esMixto(grupoB.getByRole("checkbox", { name: fijas!.titulo, exact: true }))).toBe(true);

      // Cancelar descarta sin guardar ni descargar; el foco vuelve a «Excel del lote».
      const puts: string[] = [];
      page.on("request", (r) => {
        if (esPut(r)) puts.push(r.url());
      });
      await dialogo(page).getByRole("checkbox", { name: "Todas las columnas" }).click();
      await dialogo(page).getByRole("button", { name: "Cancelar" }).click();
      await expect(dialogo(page)).toHaveCount(0);
      await expect(botonExcel(page)).toBeFocused();
      await page.waitForTimeout(500);
      expect(puts, "Cancelar no guarda").toHaveLength(0);
    });
  });

  test("PUT de la preferencia en error: el Excel se descarga igual y queda «Guardar de nuevo»", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    test.skip(lotes.length === 0, "Depende del lote del primer test (modo serie)");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!, `/diagnosticos/${lotes[0].id}`);
    await abrirSelector(page);
    // Fuerza un cambio para que haya PUT: «Restablecer» marca todo el catálogo; si ya está todo, se quita una columna.
    const restablecer = dialogo(page).getByRole("button", { name: "Restablecer" });
    if ((await restablecer.getAttribute("aria-disabled")) === "true") await dialogo(page).getByRole("group").first().getByRole("listitem").last().getByRole("checkbox").click();
    else await restablecer.click();
    // page.route: el PRÓXIMO PUT responde 500; los demás van a la API real.
    const fallo = await fallarUnaVez(page, "PUT", PREFERENCIA, { status: 500, code: "ERROR_INTERNO", error: "Error interno." });
    const [descarga] = await Promise.all([page.waitForEvent("download"), descargarExcel(page).click()]);
    expect(fallo.usado()).toBe(true);
    expect(descarga.suggestedFilename()).toBe(`${lotes[0].nombre}.xlsx`);
    const aviso = page.getByRole("region", { name: "Descargas del lote" });
    await expect(aviso.getByText("No se guardó tu selección de columnas")).toBeVisible();
    await expect(
      aviso.getByText("El Excel se descargó con las columnas que elegiste. La próxima vez el selector abrirá con la selección anterior."),
    ).toBeVisible();
    const [put] = await Promise.all([page.waitForResponse((r) => esPut(r.request())), aviso.getByRole("button", { name: "Guardar de nuevo" }).click()]);
    expect(put.ok()).toBe(true);
    await expect(aviso.getByText("No se guardó tu selección de columnas")).toHaveCount(0);
  });

  test("GET de la preferencia en error: «No se cargaron tus columnas», Reintentar, y la descarga va sin `columnas`", async ({ page }) => {
    exigirCliente();
    test.setTimeout(240_000);
    test.skip(lotes.length === 0, "Depende del lote del primer test (modo serie)");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!, `/diagnosticos/${lotes[0].id}`);
    // page.route: todas las GET de la preferencia fallan hasta quitar() (next dev puede pedirla dos veces al montar).
    const fallo = await fallarUnaVez(page, "GET", PREFERENCIA, { status: 500, code: "ERROR_INTERNO", error: "Error interno." }, { siempre: true });
    await botonExcel(page).click();
    await expect(dialogo(page)).toBeVisible();
    await expect(dialogo(page).getByText("No se cargaron tus columnas")).toBeVisible();
    await expect(dialogo(page).getByText("Puedes reintentar o descargar con tu selección guardada.")).toBeVisible();
    await expect(descargarExcel(page)).not.toHaveAttribute("aria-disabled", "true");

    const [peticion, descarga] = await Promise.all([page.waitForRequest(esExcel), page.waitForEvent("download"), descargarExcel(page).click()]);
    expect(new URL(peticion.url()).searchParams.has("columnas")).toBe(false);
    expect(descarga.suggestedFilename()).toBe(`${lotes[0].nombre}.xlsx`);

    // Reintentar con la API ya sana carga las casillas (se reabre en error y se sana antes de pulsar «Reintentar»).
    await expect(dialogo(page)).toHaveCount(0);
    await botonExcel(page).click();
    await expect(dialogo(page).getByText("No se cargaron tus columnas")).toBeVisible();
    await fallo.quitar();
    await dialogo(page).getByRole("button", { name: "Reintentar" }).click();
    await expect(dialogo(page).getByRole("checkbox", { name: "Todas las columnas" })).toBeVisible();
    await expect(dialogo(page).getByText("No se cargaron tus columnas")).toHaveCount(0);
    await dialogo(page).getByRole("button", { name: "Cancelar" }).click();
  });

  test("deja la preferencia de E2E_USUARIO otra vez en «todas» (limpieza)", async ({ page }) => {
    exigirCliente();
    test.setTimeout(180_000);
    test.skip(lotes.length === 0, "Depende del lote del primer test (modo serie)");
    await entrar(page, CLIENTE.usuario!, CLIENTE.clave!, `/diagnosticos/${lotes[lotes.length - 1].id}`);
    await abrirSelector(page);
    const restablecer = dialogo(page).getByRole("button", { name: "Restablecer" });
    if ((await restablecer.getAttribute("aria-disabled")) !== "true") await restablecer.click();
    await expect(restablecer).toHaveAttribute("aria-disabled", "true");
    await expect(contador(page)).toHaveText(/^(\d+) de \1 columnas$/);
    await Promise.all([page.waitForEvent("download"), descargarExcel(page).click()]);
    const r = await page.request.get(`${APP}/api/v1/diagnostico/preferencias/excel-columnas`);
    expect(r.ok()).toBe(true);
    const pref = (await r.json()) as Preferencia;
    expect(pref.columnas.length).toBe(pref.catalogo.flatMap((g) => g.columnas).length);
  });
});

