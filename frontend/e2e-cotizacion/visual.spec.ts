import type { Page } from "playwright/test";
import { cargar, crearAnio, llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { sql } from "./db";
import { OT } from "./entorno";
import { excelLibro } from "./excel";
import { abrirTarifario, FILAS } from "./tarifario";
import { axe, capturar, sinDesborde, escribir } from "./ui";

// Va al final de la suite (orden alfabético): los tramos SOAT son globales y otra prueba comprueba el estado sin tramos.
const ANIO = 2095;
const LARGA = "Observación inventada bastante larga para comprobar que el texto no se corta ni desborda la tarjeta. ".repeat(4);

test.beforeAll(async () => {
  await crearAnio(ANIO);
  const r = await cargar(OT.id, ANIO, excelLibro("visual.xlsx", OT.codigo, ANIO, [...FILAS, { codigo: "TRASPASO", clase: "MAQUINARIA", tipo: "SIN TIPO ACTIVO", organismo: 999_999_999, observacion: LARGA }], [
    { concepto: "Parqueadero", valor: 15_000, observacion: LARGA }, { concepto: "Estampilla", tipo: "Porcentaje del avalúo", valor: 0.015 },
  ]));
  expect(r.status, r.texto).toBe(200);
  const tramos = (await llamar("superA", "GET", "/api/v1/admin/plataforma/soat-displacement-bands")).json.items;
  if (tramos.length === 0) await llamar("superA", "POST", "/api/v1/admin/plataforma/soat-displacement-bands", { code: "E2E_V", name: "Todos", minCc: 0, maxCc: null });
});

const empresa = () => sql("SELECT home_tenant_id FROM identity.users WHERE email = 'e2e.super.a@flit.local'")[0][0];
const dialogo = (p: Page) => p.getByRole("dialog");

const PANTALLAS: Record<string, (p: Page) => Promise<unknown>> = {
  clases: async (p) => {
    await p.goto("/admin/plataforma/clases-tarifario");
    await expect(p.getByText("Motocarro").first()).toBeVisible();
  },
  tarifario: async (p) => {
    await abrirTarifario(p, OT.id, ANIO);
    await expect(p.getByText("Parqueadero").first()).toBeVisible();
  },
  "tarifario-filas": async (p) => {
    await PANTALLAS.tarifario(p);
    await p.getByRole("heading", { name: "Filas del tarifario" }).scrollIntoViewIfNeeded();
    await p.mouse.wheel(0, 500);
  },
  "tarifario-carga": async (p) => {
    await PANTALLAS.tarifario(p);
    await p.getByRole("button", { name: /Cargar tarifario desde Excel/ }).click();
  },
  "fila-modal": async (p) => {
    await PANTALLAS.tarifario(p);
    await p.getByRole("button", { name: "Editar TRASPASO · Fila base · CARRO" }).click();
    await expect(dialogo(p)).toBeVisible();
  },
  "cobro-modal": async (p) => {
    await PANTALLAS.tarifario(p);
    await p.getByRole("button", { name: /^Editar cobro/ }).first().click();
    await expect(dialogo(p)).toBeVisible();
  },
  soat: async (p) => {
    await p.goto(`/admin/plataforma/tarifas-soat?year=${ANIO}`);
    await expect(p.getByRole("textbox", { name: /^Valor de CARRO/ }).first()).toBeVisible();
  },
  tramos: async (p) => {
    await PANTALLAS.soat(p);
    await p.getByRole("tab", { name: "Tramos" }).click();
  },
  "tramo-modal": async (p) => {
    await PANTALLAS.tramos(p);
    await p.getByRole("button", { name: "Nuevo tramo" }).click();
  },
  "servicio-flit": async (p) => {
    await p.goto(`/admin/companies/${empresa()}`);
    await p.getByRole("tab", { name: "Servicio FLIT" }).or(p.getByRole("button", { name: "Servicio FLIT" })).first().click();
    await expect(p.getByRole("textbox", { name: /^Valor de .*, en pesos$/ }).first()).toBeVisible();
  },
};

const VISTAS = [
  { nombre: "375", ancho: 375, alto: 667 },
  { nombre: "768", ancho: 768, alto: 1024 },
  { nombre: "1440", ancho: 1440, alto: 900 },
  { nombre: "zoom-200", ancho: 720, alto: 450 }, // 1440x900 al 200 %
  { nombre: "1440-oscuro", ancho: 1440, alto: 900, oscuro: true },
  { nombre: "375-oscuro", ancho: 375, alto: 667, oscuro: true },
];

for (const v of VISTAS) {
  test(`Visual ${v.nombre}: sin desborde y sin violaciones de axe`, async ({ paginaComo }, info) => {
    test.setTimeout(300_000);
    const p = await paginaComo("superA", v);
    for (const [nombre, abrir] of Object.entries(PANTALLAS)) {
      await test.step(nombre, async () => {
        await abrir(p);
        await p.waitForTimeout(500);
        await capturar(p, info, nombre);
        await sinDesborde(p);
        const modal = nombre.endsWith("-modal");
        const fallos = await axe(p, modal ? '[role="dialog"]' : "main");
        if (fallos.length) await info.attach(`axe-${nombre}`, { body: fallos.join("\n"), contentType: "text/plain" });
        expect.soft(fallos, nombre).toEqual([]);
        if (modal) {
          // El botón de guardar se alcanza sin salir del modal, también con poco alto.
          await expect.soft(dialogo(p).getByRole("button", { name: /^(Guardar|Crear)/ }).last(), nombre).toBeInViewport();
          await p.keyboard.press("Escape");
        }
      });
    }
  });
}

test("Teclado: el modal retiene el foco, Escape lo devuelve al lápiz y la lista abierta se cierra antes que el modal", async ({ paginaComo }) => {
  const p = await paginaComo("superA");
  await PANTALLAS.tarifario(p);
  const lapiz = p.getByRole("button", { name: "Editar TRASPASO · Fila base · CARRO" });
  await lapiz.focus();
  await p.keyboard.press("Enter");
  await expect(dialogo(p)).toBeVisible();
  for (let i = 0; i < 30; i++) await p.keyboard.press("Tab");
  expect(await p.evaluate(() => !!document.activeElement?.closest('[role="dialog"]')), "Tab no sale del modal").toBe(true);
  await dialogo(p).getByRole("combobox", { name: /CLASE/ }).click();
  await p.keyboard.press("Escape");
  await expect(dialogo(p)).toBeVisible();
  await p.keyboard.press("Escape");
  await expect(dialogo(p)).toBeHidden();
  await expect(lapiz).toBeFocused();
});

test("Teclado a 768: las filas en tarjeta no dejan paradas de Tab invisibles", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA", { ancho: 768, alto: 1024 });
  await PANTALLAS.tarifario(p);
  await p.getByRole("button", { name: "Nueva fila" }).focus();
  const invisibles: string[] = [];
  for (let i = 0; i < 15; i++) {
    await p.keyboard.press("Tab");
    const r = await p.evaluate(() => {
      const e = document.activeElement as HTMLElement;
      const c = e.getBoundingClientRect();
      return { nombre: e.getAttribute("aria-label") ?? e.textContent?.slice(0, 40) ?? e.tagName, visible: c.width > 1 && c.height > 1 };
    });
    if (!r.visible) invisibles.push(r.nombre);
  }
  await capturar(p, info, "foco");
  expect(invisibles).toEqual([]);
});

test("HU15296 a 375x667 y 1440x700: el 409 y el 500 se ven en el modal", async ({ paginaComo }, info) => {
  for (const [ancho, alto] of [[375, 667], [1440, 700]]) {
    const p = await paginaComo("superA", { ancho, alto });
    for (const [status, texto] of [[409, "Otra persona cambió esta fila."], [500, "No se pudo guardar la fila."]] as const) {
      await PANTALLAS["fila-modal"](p);
      await p.route(/\/rows\//, (r) => r.fulfill({ status, json: { error: status === 409 ? "conflicto_concurrencia" : "x" } }));
      await escribir(dialogo(p).getByLabel("TOTAL (pesos)"), "1");
      await dialogo(p).getByRole("button", { name: "Guardar" }).click();
      await expect(dialogo(p).getByText(texto)).toBeInViewport();
      await capturar(p, info, `${ancho}-${status}`);
      await p.unroute(/\/rows\//);
    }
  }
  expect((await llamar("superA", "GET", rutaTarifario(OT.id, ANIO))).json.items).toHaveLength(5);
});
