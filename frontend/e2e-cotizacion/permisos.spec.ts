import { crearAnio, llamar, rutaTarifario } from "./api";
import { expect, test } from "./base";
import { OT } from "./entorno";
import { abrirTarifario } from "./tarifario";
import { capturar } from "./ui";

const ANIO = 2091;
const CERO = "00000000-0000-0000-0000-000000000001";
test.beforeAll(() => crearAnio(ANIO));

const RUTAS: [string, string, unknown?][] = [
  ["GET", "/api/v1/admin/plataforma/vehicle-tariff-classes"],
  ["POST", "/api/v1/admin/plataforma/vehicle-tariff-classes", { code: "E2EX", name: "x" }],
  ["GET", "/api/v1/admin/plataforma/runt-vehicle-class-maps"],
  ["PUT", "/api/v1/admin/plataforma/runt-vehicle-class-maps", []],
  ["GET", `/api/v1/admin/transit-offices/${OT.id}/vehicle-class-maps`],
  ["GET", "/api/v1/admin/plataforma/company-tariff-years"],
  ["POST", "/api/v1/admin/plataforma/company-tariff-years", { year: 2099 }],
  ["GET", "/api/v1/admin/plataforma/ot-tariff-options"],
  ["GET", "/api/v1/admin/plataforma/ot-tariff-template"],
  ["GET", rutaTarifario(OT.id, ANIO)],
  ["POST", `${rutaTarifario(OT.id, ANIO)}/rows`, {}],
  ["PUT", `${rutaTarifario(OT.id, ANIO)}/rows/${CERO}`, {}],
  ["DELETE", `${rutaTarifario(OT.id, ANIO)}/rows/${CERO}?rowVersion=0`],
  ["GET", `${rutaTarifario(OT.id, ANIO)}/imports`],
  ["POST", `${rutaTarifario(OT.id, ANIO)}/imports/${CERO}/confirm`],
  ["PUT", `${rutaTarifario(OT.id, ANIO)}/settings`, { chargesTaxOrSemaforizacion: true }],
  ["GET", `${rutaTarifario(OT.id, ANIO)}/additional-charges`],
  ["POST", `${rutaTarifario(OT.id, ANIO)}/additional-charges`, {}],
  ["GET", "/api/v1/admin/plataforma/soat-displacement-bands"],
  ["POST", "/api/v1/admin/plataforma/soat-displacement-bands", {}],
  ["GET", `/api/v1/admin/plataforma/soat-renewal-tariffs/${ANIO}`],
  ["PUT", `/api/v1/admin/plataforma/soat-renewal-tariffs/${ANIO}`, { items: [] }],
  ["GET", `/api/v1/admin/companies/${CERO}/flit-service-tariffs/${ANIO}`],
  ["PUT", `/api/v1/admin/companies/${CERO}/flit-service-tariffs/${ANIO}`, { items: [] }],
];

test("Permisos: las rutas de F1 a F3 dan 403 a un usuario sin permiso y 401 sin sesión", async () => {
  for (const [metodo, ruta, cuerpo] of RUTAS) {
    expect.soft((await llamar("sinPermiso", metodo, ruta, cuerpo)).status, `${metodo} ${ruta}`).toBe(403);
    expect.soft((await llamar(null, metodo, ruta, cuerpo)).status, `sin sesión ${metodo} ${ruta}`).toBe(401);
  }
});

test("Permisos: las pantallas no muestran datos ni acciones a un usuario sin permiso", async ({ paginaComo }, info) => {
  const p = await paginaComo("sinPermiso");
  for (const [nombre, ruta] of [
    ["clases", "/admin/plataforma/clases-tarifario"],
    ["soat", `/admin/plataforma/tarifas-soat?year=${ANIO}`],
    ["tarifario", `/admin/transit-offices/${OT.id}/tarifario?year=${ANIO}`],
  ]) {
    await p.goto(ruta);
    await p.waitForTimeout(4000);
    await capturar(p, info, nombre);
    await expect.soft(p.getByRole("button", { name: /^(Nueva clase|Nuevo tramo|Nuevo año|Nueva fila|Guardar)$/ }), nombre).toHaveCount(0);
  }
});

test("Permisos: si se pierde el permiso con la pantalla abierta, el 403 se explica", async ({ paginaComo }, info) => {
  const p = await paginaComo("superA");
  await abrirTarifario(p, OT.id, ANIO);
  // El rol de Super Admin no se puede quitar a mitad de sesión sin cerrar la cuenta: se simula solo la respuesta 403.
  await p.route(/\/settings$/, (r) => r.fulfill({ status: 403, body: "" }));
  await p.getByRole("switch").filter({ visible: true }).last().click();
  await expect(p.getByText("No tienes permiso para administrar el tarifario de este organismo.")).toBeVisible();
  await capturar(p, info, "403");
});
