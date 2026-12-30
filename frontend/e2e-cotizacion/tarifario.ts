import { expect, type Page } from "playwright/test";
import type { FilaExcel } from "./excel";
import { conPeticion } from "./ui";

/** Valores inventados. */
export const FILAS: FilaExcel[] = [
  { codigo: "TRASPASO", tipo: "TRASPASO_STANDARD", organismo: 210_000, runt: 69_000 },
  { codigo: "TRASPASO", clase: "MOTO", tipo: "TRASPASO_STANDARD", organismo: 120_000, runt: 40_000 },
  { codigo: "CAMBIO_COLOR", tipo: "CAMBIO_COLOR", organismo: 95_000, runt: 20_000, total: 999_000, observacion: "Dato inventado" },
  { codigo: "BLINDAJE", tipo: "BLINDAJE", variante: "Nivel 3", organismo: 80_000 },
];

export async function abrirTarifario(p: Page, ot: string, anio: number) {
  await p.goto(`/admin/transit-offices/${ot}/tarifario?year=${anio}`);
  await expect(p.getByRole("heading", { name: "Filas del tarifario" })).toBeVisible({ timeout: 60_000 });
  await filasLeidas(p);
}

/** La tarjeta de carga se abre o se pliega sola según haya filas: antes de usarla hay que esperar a que se lean. */
const filasLeidas = (p: Page) =>
  expect(p.getByText(/filas? vigentes?|Este año aún no tiene tarifario/).first()).toBeVisible({ timeout: 60_000 });

export async function previsualizar(p: Page, excel: { name: string; mimeType: string; buffer: Buffer }) {
  await filasLeidas(p);
  const tarjeta = p.getByRole("button", { name: /Cargar tarifario desde Excel/ });
  if ((await tarjeta.getAttribute("aria-expanded")) === "false") await tarjeta.click();
  await p.locator('input[type="file"]').setInputFiles(excel);
  return conPeticion(p, "POST", /imports\/preview$/, () => p.getByRole("button", { name: "Previsualizar carga" }).click());
}

/** Confirma la vista previa abierta, también si pide un segundo «sí» en el modal. */
export async function confirmar(p: Page) {
  return conPeticion(p, "POST", /imports\/[^/]+\/confirm$/, async () => {
    await p.getByRole("button", { name: "Confirmar carga" }).click();
    await p.getByRole("dialog").getByRole("button", { name: "Confirmar carga" }).click();
  });
}

export const filaDe = (p: Page, anio: number, nombre: string) =>
  p.getByRole("table", { name: `Filas del tarifario ${anio}` }).getByRole("row").filter({ has: p.getByRole("button", { name: `Editar ${nombre}` }) });
