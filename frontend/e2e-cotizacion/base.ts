/* eslint-disable react-hooks/rules-of-hooks -- `use` es el callback de las fixtures de Playwright, no un hook de React */
import { test as base, type Page } from "playwright/test";
import { join } from "node:path";
import { CARPETA_AUTH, type Rol } from "./entorno";

/** Errores de consola y respuestas 5xx de una página: quedan adjuntos a la prueba. */
export const test = base.extend<{ paginaComo: (rol: Rol, opciones?: { ancho?: number; alto?: number; oscuro?: boolean }) => Promise<Page> }>({
  paginaComo: async ({ browser }, use, info) => {
    const cerrar: Array<() => Promise<void>> = [];
    const avisos: string[] = [];
    await use(async (rol, o = {}) => {
      const ctx = await browser.newContext({
        storageState: join(CARPETA_AUTH, `${rol}.json`),
        viewport: { width: o.ancho ?? 1440, height: o.alto ?? 900 },
      });
      if (o.oscuro) await ctx.addInitScript(() => localStorage.setItem("flit-theme", "dark"));
      cerrar.push(() => ctx.close());
      const page = await ctx.newPage();
      page.on("pageerror", (e) => avisos.push(`[${rol}] pageerror ${e.message}`));
      page.on("console", (m) => m.type() === "error" && avisos.push(`[${rol}] console ${m.text().slice(0, 400)}`));
      page.on("response", (r) => r.status() >= 500 && avisos.push(`[${rol}] ${r.status()} ${r.request().method()} ${r.url()}`));
      return page;
    });
    if (avisos.length) await info.attach("avisos", { body: [...new Set(avisos)].join("\n"), contentType: "text/plain" });
    for (const c of cerrar) await c();
  },
});

export { expect } from "playwright/test";
