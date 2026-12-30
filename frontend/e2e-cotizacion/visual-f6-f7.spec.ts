import type { Locator } from "playwright/test";
import { expect, test } from "./base";
import { sql } from "./db";
import { ponerPersona } from "./escenarios";
import { abrirSimulador, llenar, ponerCaso, resultado, simularEnPantalla } from "./simulador";
import { abrirDetalle, conciliacion, conciliar, crearAprobado, empresaPropia, sembrarTarifas, type TramitePrueba } from "./tramites";
import { axe, capturar, salidos, sinDesborde, VISTAS_TRAMITE } from "./ui";

let conHistorial: TramitePrueba;
let sinHistorial: TramitePrueba;
let gestora = "";

test.beforeAll(async () => {
  await sembrarTarifas();
  gestora = sql(`SELECT legal_name FROM identity.tenants WHERE id = '${empresaPropia()}'`)[0][0];
  sinHistorial = (await crearAprobado()).t;
  const { t, cotizacion } = await crearAprobado();
  conHistorial = t;
  // Los importes más anchos que admite, y más de cinco para que aparezca «Ver todas».
  let anterior: string | null = null;
  for (const factura of [999_999_999_999, 1, 279_000, 300_000, 280_000, 987_654_321_012]) {
    const r = await conciliar(t, cotizacion.id, factura, anterior);
    expect(r.status, r.texto).toBe(201);
    anterior = r.json.items[0].id;
  }
});

/** El control se puede pulsar donde está: nada fijo, como el dock, lo cubre. */
const tapado = (l: Locator) =>
  l.evaluate((e) => {
    const r = e.getBoundingClientRect();
    const [x, y] = [Math.min(r.left + r.width / 2, r.left + 40), [r.top + 3, r.top + r.height / 2, r.bottom - 3]];
    return y.map((alto) => document.elementFromPoint(x, alto)).filter((d) => !d || !(e.contains(d) || d.contains(e)))
      .map((d) => (d ? `${d.tagName}.${String(d.className).slice(0, 60)}` : "fuera de la ventana"));
  });

for (const v of VISTAS_TRAMITE) {
  test(`Visual del simulador ${v.nombre}: vacío, con errores y con resultado`, async ({ paginaComo }, info) => {
    const c = ponerCaso({ multas: [{ numero: "V-1", valor: 500_000 }, { valor: 80_000 }] });
    ponerPersona(c.comprador, [{ numero: "V-1", valor: 500_000 }]);
    const p = await paginaComo("superB", v);
    const revisar = async (nombre: string) => {
      await capturar(p, info, nombre);
      await sinDesborde(p);
      expect.soft(await axe(p), `${nombre}: axe`).toEqual([]);
    };
    await abrirSimulador(p);
    await revisar("vacio");
    const simular = p.locator("#sim-simular");
    await simular.focus();
    await p.waitForTimeout(400);
    await capturar(p, info, "simular-con-foco");
    expect.soft(await tapado(simular), "Simular a la vista al recibir el foco").toEqual([]);
    await p.keyboard.press("Enter");
    await expect(p.locator("#sim-placa")).toBeFocused();
    await p.waitForTimeout(400);
    expect.soft(await tapado(p.locator("#sim-placa")), "el campo con error a la vista").toEqual([]);
    await revisar("errores");
    await llenar(p, { placa: c.placa, gestora, venta: "30000000", vendedor: c.vendedor, comprador: c.comprador });
    await revisar("lleno");
    expect((await simularEnPantalla(p)).status).toBe(200);
    const titulo = p.getByRole("heading", { name: "Resultado de la simulación" });
    await expect(titulo).toBeFocused();
    await p.waitForTimeout(600);
    expect.soft(await tapado(titulo), "el título del resultado a la vista").toEqual([]);
    await revisar("resultado");
    await capturar(p, info, "resultado-bloque", resultado(p));
    expect.soft(await salidos(p, 'section[aria-labelledby="sim-resultado"]'), "se sale del bloque").toEqual([]);
    // El final de la página también queda por encima del dock.
    await p.keyboard.press("Control+End");
    await p.waitForTimeout(600);
    await capturar(p, info, "final");
  });

  test(`Visual de la conciliación ${v.nombre}: sin factura, con historial y confirmación`, async ({ paginaComo }, info) => {
    const p = await paginaComo("superB", v);
    const zona = conciliacion(p);
    const revisar = async (nombre: string) => {
      await capturar(p, info, nombre);
      await capturar(p, info, `${nombre}-bloque`, zona);
      expect.soft(await salidos(p, '[role="group"][aria-label="Conciliación con el organismo"]'), `${nombre}: se sale del bloque`).toEqual([]);
      expect.soft(await axe(p, '[role="group"][aria-label="Conciliación con el organismo"]'), `${nombre}: axe`).toEqual([]);
    };
    await abrirDetalle(p, sinHistorial);
    await zona.scrollIntoViewIfNeeded();
    await revisar("sin-factura");
    await abrirDetalle(p, conHistorial);
    await expect(zona.getByText("Historial de conciliaciones (6)")).toBeVisible();
    await zona.getByRole("button", { name: "Ver todas (6)" }).click();
    await zona.scrollIntoViewIfNeeded();
    await revisar("historial");
    const campo = zona.getByLabel("Valor de la factura del organismo");
    await campo.click();
    await p.keyboard.type("999999999999");
    const boton = zona.getByRole("button", { name: "Registrar factura" });
    await boton.focus();
    expect.soft(await tapado(boton), "Registrar a la vista").toEqual([]);
    await p.keyboard.press("Enter");
    await expect(zona.getByText(/^¿Registrar \$\s999\.999\.999\.999 como la nueva factura\?/)).toBeFocused();
    await revisar("confirmacion");
    await zona.getByRole("button", { name: "Cancelar" }).click();
    await campo.fill("0");
    await boton.click();
    await revisar("error");
  });
}
