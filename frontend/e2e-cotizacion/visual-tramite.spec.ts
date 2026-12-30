import type { Page } from "playwright/test";
import { llamar } from "./api";
import { expect, test } from "./base";
import { lit, sql } from "./db";
import { ponerPersona } from "./escenarios";
import { abrirDetalle, abrirResumen, crearTramite, MONTOS, panel, pesos, ponerOrganismo, rutaCotizacion, sembrarTarifas, tarjeta, type TramitePrueba } from "./tramites";
import { axe, capturar, sinDesborde } from "./ui";

/** El caso que más ensancha: total de 12 dígitos, 17 clases, nombres de 80 y la tarifa usada fuera de lo que se ve al empezar. */
const DERECHOS = 987_654_321_000;
const LARGA = "Zorra de prueba con un nombre inventado muy largo para revisar que nada se corta".padEnd(80, "x");
let lleno: TramitePrueba;
let vacio: TramitePrueba;
let total = 0;

test.beforeAll(async () => {
  await sembrarTarifas();
  sql(`INSERT INTO catalogs.vehicle_tariff_classes (code, name)
      SELECT 'E2E_V' || lpad(n::text, 2, '0'), CASE n WHEN 12 THEN ${lit(LARGA)} ELSE 'Prueba ' || n END FROM generate_series(1, 12) n
      ON CONFLICT (code) DO UPDATE SET deleted_at = NULL, is_active = true;
    INSERT INTO catalogs.runt_vehicle_class_maps (runt_class_normalized, vehicle_tariff_class_id) SELECT 'E2E VISUAL', id FROM catalogs.vehicle_tariff_classes WHERE code = 'E2E_V12'
      AND NOT EXISTS (SELECT 1 FROM catalogs.runt_vehicle_class_maps WHERE runt_class_normalized = 'E2E VISUAL');`);
  const clases = sql("SELECT code FROM catalogs.vehicle_tariff_classes WHERE is_active AND deleted_at IS NULL AND code NOT IN ('CARRO', 'MOTO', 'E2E_V12')").map(([c]) => c);
  // Cada código del organismo se liga a un tipo de trámite distinto, hasta llenar la rejilla.
  const codigos = sql("SELECT code FROM catalogs.ot_tariff_procedure_codes WHERE is_active AND code NOT IN ('TRASPASO', 'CAMBIO_COLOR') ORDER BY code").map(([c]) => c);
  const tipos = sql("SELECT code FROM tramites.procedure_types WHERE is_active AND code NOT IN ('TRASPASO_STANDARD', 'CAMBIO_COLOR') ORDER BY name").map(([c]) => c);
  await ponerOrganismo(210_000, "SI", [
    { codigo: "TRASPASO", clase: "E2E_V12", tipo: "TRASPASO_STANDARD", organismo: DERECHOS },
    ...clases.map((clase) => ({ codigo: "TRASPASO", clase, tipo: "TRASPASO_STANDARD", organismo: 987_654_321 })),
    ...tipos.slice(0, codigos.length).map((tipo, i) => ({ codigo: codigos[i], tipo, organismo: 50_000 })),
  ]);
  lleno = crearTramite({ venta: 30_000_000, vehiculo: { clase: "E2E VISUAL", multas: [{ numero: "05001000000012345678901234", valor: 500_000 }, { valor: 80_000 }] } });
  ponerPersona(lleno.comprador, [{ numero: "05001000000012345678901234", valor: 500_000 }]);
  vacio = crearTramite();
  const r = await llamar("gestor", "POST", rutaCotizacion(lleno.id), { currentQuoteId: null });
  expect(r.status, r.texto).toBe(200);
  total = r.json.totalCop;
  expect(r.json.matrix.classes).toHaveLength(17);
  // Sin SOAT: la clase de prueba no tiene tarifa.
  expect(total).toBe(DERECHOS + 380_000 + MONTOS.servicio + 580_000);
});
test.afterAll(async () => {
  sql("UPDATE catalogs.vehicle_tariff_classes SET deleted_at = now(), is_active = false WHERE code LIKE 'E2E_V%'");
  await ponerOrganismo();
});

const VISTAS = [
  { nombre: "375", ancho: 375, alto: 667 },
  { nombre: "768", ancho: 768, alto: 1024 },
  { nombre: "1023", ancho: 1023, alto: 768 },
  { nombre: "1024", ancho: 1024, alto: 768 },
  { nombre: "1440", ancho: 1440, alto: 900 },
  { nombre: "zoom-200", ancho: 720, alto: 450 }, // 1440x900 al 200 %
  { nombre: "1440-oscuro", ancho: 1440, alto: 900, oscuro: true },
  { nombre: "375-oscuro", ancho: 375, alto: 667, oscuro: true },
];

/** Partes del bloque que se salen de él sin estar en una caja con desplazamiento propio. */
const salidos = (p: Page, selector: string) =>
  p.evaluate((sel) => {
    const zona = document.querySelector(sel)!;
    const borde = zona.getBoundingClientRect().right + 1;
    return [...zona.querySelectorAll<HTMLElement>("*")].filter((e) => {
      const r = e.getBoundingClientRect();
      const caja = e.parentElement?.closest('[role="region"][tabindex="0"]');
      return r.width > 1 && r.right > borde && !(caja && zona.contains(caja));
    }).map((e) => `${e.tagName} ${(e.textContent ?? "").trim().slice(0, 50)} ${Math.round(e.getBoundingClientRect().right - borde)}px`).slice(0, 5);
  }, selector);

for (const v of VISTAS) {
  test(`Visual del trámite ${v.nombre}: Resumen y detalle, llenos y vacíos`, async ({ paginaComo }, info) => {
    test.setTimeout(300_000);
    const p = await paginaComo("gestor", v);
    const revisar = async (nombre: string, selector: string) => {
      await capturar(p, info, nombre);
      await capturar(p, info, `${nombre}-bloque`, p.locator(selector));
      expect.soft(await salidos(p, selector), `${nombre}: se sale del bloque`).toEqual([]);
      const fallos = await axe(p, selector);
      expect.soft(fallos, `${nombre}: axe`).toEqual([]);
    };
    const matriz = async (zona: ReturnType<typeof panel>, nombre: string) => {
      const ancho = v.ancho >= 1024;
      await expect.soft(zona.getByRole("table"), nombre).toHaveCount(ancho ? 1 : 0);
      const lista = zona.getByLabel("Clase de vehículo", { exact: true });
      await expect.soft(lista, nombre).toBeVisible({ visible: !ancho });
      if (!ancho) {
        await zona.getByRole("button", { name: /Ver los demás trámites/ }).click();
        await capturar(p, info, `${nombre}-tarifas`, zona);
        expect.soft(await salidos(p, nombre === "resumen" ? '[data-testid="cotizacion-tramite-panel"]' : "#detalle-panel-cotizacion"), nombre).toEqual([]);
        await lista.selectOption({ label: "Carro" });
        await expect.soft(zona.getByText("$ 279.000", { exact: true }).filter({ visible: true }), nombre).toBeVisible();
        return;
      }
      const celda = zona.getByRole("cell", { name: /Usada/ });
      await celda.scrollIntoViewIfNeeded();
      await zona.getByRole("table").scrollIntoViewIfNeeded();
      await capturar(p, info, `${nombre}-matriz`);
    };

    await test.step("Resumen lleno", async () => {
      await abrirResumen(p, lleno);
      await expect(panel(p).getByText(pesos(total), { exact: true })).toBeVisible();
      await panel(p).scrollIntoViewIfNeeded();
      await revisar("resumen-lleno", '[data-testid="cotizacion-tramite-panel"]');
      await matriz(panel(p), "resumen");
      await sinDesborde(p);
    });
    await test.step("Resumen vacío", async () => {
      await abrirResumen(p, vacio);
      await expect(panel(p).getByRole("button", { name: "Cotizar" })).toBeVisible();
      await panel(p).scrollIntoViewIfNeeded();
      await revisar("resumen-vacio", '[data-testid="cotizacion-tramite-panel"]');
    });
    await test.step("Detalle lleno", async () => {
      await abrirDetalle(p, lleno);
      await expect(tarjeta(p).getByText(pesos(total), { exact: true })).toBeVisible();
      await tarjeta(p).scrollIntoViewIfNeeded();
      await revisar("detalle-lleno", "#detalle-panel-cotizacion");
      await matriz(tarjeta(p), "detalle");
      // Los pasos tienen su propio desplazamiento: el abierto queda a la vista.
      await p.locator("#detalle-tab-cotizacion").scrollIntoViewIfNeeded();
      await capturar(p, info, "detalle-pasos");
      expect.soft(await p.locator("#detalle-tab-cotizacion").evaluate((t) => {
        const [a, b] = [t.getBoundingClientRect(), t.closest('[role="tablist"]')!.parentElement!.getBoundingClientRect()];
        return a.left >= b.left - 1 && a.right <= b.right + 1;
      }), "la pestaña Cotización se ve en los pasos").toBe(true);
      // A 375 el modal desborda por «Solicitar revocatoria», ajeno a la cotización.
      if (v.ancho >= 768) expect.soft(await p.getByRole("dialog").evaluate((d) => [d, ...d.querySelectorAll("*")]
        .filter((e) => /auto|scroll/.test(getComputedStyle(e).overflowX) && !e.matches('[role="region"][tabindex="0"], :has(> [role="tablist"])') && e.scrollWidth > e.clientWidth + 1)
        .map((e) => `${e.tagName}.${e.className} ${e.scrollWidth}>${e.clientWidth}`)), "el modal no se desplaza a lo ancho").toEqual([]);
    });
  });
}

test("Teclado: Cotizar con Enter lleva el foco al resultado; los desplegables y las tarifas se usan sin ratón", async ({ paginaComo }) => {
  const t = crearTramite({ vehiculo: { demoraRuntMs: 1000 } });
  const p = await paginaComo("gestor");
  await abrirResumen(p, t);
  await panel(p).getByRole("button", { name: "Cotizar" }).focus();
  await p.keyboard.press("Enter");
  await expect(panel(p).getByText("Cotización actualizada.")).toBeVisible();
  await expect(panel(p).getByRole("heading", { name: "Total estimado" })).toBeFocused();
  const desglose = panel(p).getByRole("button", { name: "Ver desglose" });
  await desglose.focus();
  await p.keyboard.press("Enter");
  await expect(panel(p).getByRole("button", { name: "Ocultar desglose" })).toBeFocused();
});

test("Teclado: la rejilla de tarifas se desplaza con las flechas", async ({ paginaComo }) => {
  const p = await paginaComo("gestor", { ancho: 1024, alto: 768 });
  await abrirResumen(p, lleno);
  const tarifas = panel(p).getByRole("region", { name: /Tarifas por trámite y clase/ });
  await tarifas.focus();
  const antes = await tarifas.evaluate((e) => e.scrollLeft);
  expect(antes).toBeGreaterThan(0);
  await p.keyboard.press("ArrowLeft");
  await expect.poll(() => tarifas.evaluate((e) => e.scrollLeft)).toBeLessThan(antes);
});

test("Las tarifas se abren con la celda usada a la vista, aunque esté lejos", async ({ paginaComo }, info) => {
  const p = await paginaComo("gestor", { ancho: 1024, alto: 768 });
  await abrirResumen(p, lleno);
  const celda = panel(p).getByRole("cell", { name: /Usada/ });
  await panel(p).getByRole("region", { name: /Tarifas por trámite y clase/ }).scrollIntoViewIfNeeded();
  await expect(celda).toBeInViewport({ ratio: 0.9 });
  await capturar(p, info, "celda-usada");
});

test("Super Admin en el detalle: la cotización se ve aunque la conciliación aún no tenga servicio", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirDetalle(p, lleno);
  await expect(tarjeta(p).getByText(pesos(total), { exact: true })).toBeVisible();
  await expect(p.getByRole("heading", { name: "Conciliación con el organismo" })).toBeVisible();
  await capturar(p, info, "super-admin", p.locator("#detalle-panel-cotizacion"));
});
