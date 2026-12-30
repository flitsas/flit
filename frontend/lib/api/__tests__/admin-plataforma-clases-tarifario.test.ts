// HU #15291 — cliente de clases y mapeos: el código de error del servidor llega completo (también en 422) y se traduce.
// Uso de ejemplo: mensajeErrorClasesTarifario(err) → texto en español para el aviso del modal.
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  createVehicleTariffClass,
  mensajeErrorClasesTarifario,
  upsertRuntVehicleClassMaps,
  upsertTransitOfficeVehicleClassMaps,
} from "../admin-plataforma-clases-tarifario";

function responder(status: number, body: unknown) {
  const fetchMock = vi.fn<typeof fetch>(
    async () =>
      new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } }),
  );
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

async function mensajeDe(llamada: () => Promise<unknown>): Promise<string> {
  try {
    await llamada();
  } catch (err) {
    return mensajeErrorClasesTarifario(err);
  }
  throw new Error("la llamada debía fallar");
}

describe("cliente de clases de tarifario — errores", () => {
  afterEach(() => vi.unstubAllGlobals());

  it.each([
    [422, "clase_inactiva", "La clase canónica está inactiva. Elige una clase activa o reactívala en «Clases canónicas»."],
    [404, "mapa_no_encontrado", "Este mapeo ya no existe. Recarga la página para ver la lista vigente."],
    [422, "estado_obligatorio", "Indica si el mapeo queda activo o inactivo."],
    [422, "nombre_invalido", "Usa máximo 80 caracteres, sin tabulaciones ni saltos de línea."],
    [422, "clase_runt_invalida", "La clase RUNT admite máximo 80 caracteres, sin tabulaciones ni saltos de línea."],
    [422, "clase_ot_invalida", "La etiqueta del organismo admite máximo 80 caracteres, sin tabulaciones ni saltos de línea."],
    [422, "limite_mapeos", "Puedes guardar hasta 500 equivalencias por vez."],
    [422, "mapa_vacio", "No hay equivalencias para guardar."],
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo."],
  ])("traduce el %i %s en los dos PUT de mapeos", async (status, codigo, copy) => {
    responder(status, { error: codigo });
    expect(await mensajeDe(() => upsertRuntVehicleClassMaps([{ runtClass: "AUTOMOVIL", isActive: true }]))).toBe(copy);
    expect(
      await mensajeDe(() => upsertTransitOfficeVehicleClassMaps("ot-1", [{ otClass: "AUTO", isActive: true }])),
    ).toBe(copy);
  });

  it("un 422 sin código conserva el mensaje genérico", async () => {
    responder(422, { errors: [] });
    expect(await mensajeDe(() => upsertRuntVehicleClassMaps([{ runtClass: "A", isActive: true }]))).toBe(
      "No se pudo completar la solicitud. Inténtalo de nuevo.",
    );
  });

  it("el alta de clase lleva isActive en el POST", async () => {
    const fetchMock = responder(201, { id: "c", code: "CAMION", name: "Camión", isActive: false });
    await createVehicleTariffClass({ code: "CAMION", name: "Camión", isActive: false });
    expect(JSON.parse(String(fetchMock.mock.calls[0][1]?.body))).toEqual({
      code: "CAMION",
      name: "Camión",
      isActive: false,
    });
  });
});
