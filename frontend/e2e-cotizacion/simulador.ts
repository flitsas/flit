import { expect, type Page } from "playwright/test";
import { llamar } from "./api";
import type { Rol } from "./entorno";
import { ponerPersona, ponerVehiculo, type Vehiculo } from "./escenarios";
import { OT } from "./entorno";
import { conPeticion, elegir } from "./ui";

export const SIMULAR = "/api/v1/admin/plataforma/quote-simulations";
export const PANTALLA = "/admin/plataforma/simulador-cotizacion";

let consecutivo = 0;

/** Placa y documentos inventados que no están en ningún trámite. */
export function ponerCaso(vehiculo: Vehiculo = {}) {
  consecutivo += 1;
  const n = String((Date.now() + consecutivo) % 100_000).padStart(5, "0");
  const caso = { placa: `Y${String.fromCharCode(65 + (Number(n) % 26))}${n}`, comprador: `9101${n}`, vendedor: `9102${n}` };
  ponerVehiculo(caso.placa, { clase: "AUTOMOVIL", organismo: OT.nombre, cilindraje: 1300, modelo: 2020, soat: "vencido", fasecolda: 38_000_000, ...vehiculo });
  ponerPersona(caso.comprador, []);
  ponerPersona(caso.vendedor, []);
  return caso;
}

export const simular = (cuerpo: unknown, rol: Rol | null = "superA", empresa?: string) => llamar(rol, "POST", SIMULAR, cuerpo, empresa);

export async function abrirSimulador(p: Page) {
  await p.goto(PANTALLA);
  await expect(p.locator("#sim-tipo")).toBeEnabled({ timeout: 60_000 });
  await expect(p.locator("#sim-gestora")).toBeEnabled();
}

/** Escribe el formulario como una persona. Los documentos son CC. */
export async function llenar(p: Page, o: { placa: string; tipo?: string; gestora?: string; venta?: string; vendedor?: string; comprador?: string }) {
  await p.locator("#sim-placa").fill(o.placa);
  await elegir(p.locator("#sim-tipo"), o.tipo ?? "Traspaso");
  await elegir(p.locator("#sim-gestora"), o.gestora ?? "FLIT Operaciones");
  if (o.venta) {
    await p.locator("#sim-venta").click();
    await p.keyboard.type(o.venta);
  }
  for (const [campo, numero] of [["docVendedor", o.vendedor], ["docPropietario", o.comprador]] as const) {
    if (!numero) continue;
    await p.locator(`#sim-${campo}Tipo`).selectOption("CC");
    await p.locator(`#sim-${campo}Numero`).fill(numero);
  }
}

export const simularEnPantalla = (p: Page) => conPeticion(p, "POST", /\/quote-simulations$/, () => p.locator("#sim-simular").click());
export const resultado = (p: Page) => p.getByRole("region", { name: "Resultado de la simulación" });
