// HU #15307 — textos de motivos y errores de la cotización (spec-ui-f5-cotizacion §6).
// Uso de ejemplo: textoMotivo("soat_vigente") → "El SOAT está vigente."
import { describe, expect, it } from "vitest";
import { errorAlCotizar, errorDeLectura, textoMotivo } from "../cotizacion-textos";

const falla = (status: number, problem: Record<string, unknown> | null = null) =>
  Object.assign(new Error("texto crudo del servidor"), { status, problem });
const codigo = (status: number, error: string, resto = {}) => falla(status, { error, ...resto });

describe("Motivos de los rubros (A-2)", () => {
  it.each([
    ["clase_runt_ausente", "El RUNT no informó la clase del vehículo."],
    ["clase_sin_mapeo", "La clase del vehículo no tiene equivalencia en las tarifas."],
    ["organismo_no_identificado", "No se identificó el organismo de tránsito."],
    ["organismo_no_habilitado", "El organismo del vehículo no está habilitado para esta gestora."],
    ["anio_sin_tarifario", "No hay tarifas para este año."],
    ["tarifa_organismo_no_encontrada", "El organismo no tiene tarifa para este trámite y esta clase."],
    ["no_es_traspaso", "Solo aplica en traspasos."],
    ["sin_vendedor", "El trámite no tiene vendedor registrado."],
    ["vendedor_juridico", "El vendedor es persona jurídica."],
    ["avaluo_no_disponible", "No se obtuvo el avalúo de Fasecolda."],
    ["venta_no_registrada", "Falta el valor de venta."],
    ["vendedor_no_informado", "No se indicó si el vendedor es persona natural o jurídica."],
    ["servicio_flit_sin_tarifa", "No hay tarifa del servicio FLIT para este trámite y año."],
    ["soat_vigente", "El SOAT está vigente."],
    ["soat_sin_vigencia", "El RUNT no informó la vigencia del SOAT."],
    ["cilindraje_no_disponible", "El RUNT no informó el cilindraje."],
    ["cilindraje_sin_tramo", "El cilindraje no corresponde a ningún tramo de tarifas SOAT."],
    ["soat_sin_tarifa", "No hay tarifa SOAT para esta clase y cilindraje."],
    ["sin_comparendos", "No hay comparendos pendientes."],
    ["comparendos_inhabilitados", "La consulta de comparendos no está habilitada."],
    ["sin_placa", "El vehículo no tiene placa para consultar comparendos."],
    ["comparendos_consulta_fallida", "No se pudo completar la consulta de comparendos."],
    ["comparendo_sin_valor", "Hay comparendos sin valor informado."],
    ["consulta_simulada", "La consulta es de prueba y no se usa para cotizar."],
    ["documento_no_informado", "Falta un documento para completar la consulta de comparendos."],
  ])("%s", (motivo, texto) => expect(textoMotivo(motivo)).toBe(texto));

  it.each([null, undefined, "", "codigo_nuevo", "constructor"])("%s no tiene texto", (motivo) => {
    expect(textoMotivo(motivo)).toBeNull();
  });
});

describe("Errores al cotizar (A-20)", () => {
  const GENERICO = "No pudimos cotizar el trámite. Inténtalo de nuevo.";
  it.each([
    [401, "actor_requerido", "No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.", null],
    [401, "otro", "Tu sesión expiró. Vuelve a iniciar sesión.", null],
    [403, "otro", "No tienes permiso para cotizar este trámite.", "retirar"],
    [400, "otro", "No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo.", null],
    [404, "tramite_no_encontrado", "No encontramos este trámite.", "retirar"],
    [409, "cotizacion_solo_borrador", "El trámite ya no está en borrador. No se puede cotizar.", "releer_y_retirar"],
    [409, "conflicto_concurrencia", "Algo cambió en el trámite o en su cotización mientras tanto. Revisa los datos antes de cotizar de nuevo.", "releer"],
    [409, "cotizacion_en_curso", "Ya hay una cotización en curso para este trámite. Espera un momento.", "actualizar"],
    [422, "vehiculo_no_consultable", "No hay placa o VIN para consultar el vehículo.", null],
    [422, "vehiculo_no_encontrado", "El vehículo no aparece en el RUNT. No se puede cotizar.", null],
    [422, "cotizacion_no_aplica", "Este trámite no se cotiza.", null],
    [422, "total_fuera_de_rango", "El total supera el máximo permitido. Revisa el valor de venta.", null],
    [503, "cotizacion_no_habilitada", "La cotización aún no está habilitada.", null],
    [503, "runt_no_disponible", "El RUNT no respondió. Intenta de nuevo en unos minutos.", null],
    [500, "codigo_nuevo", GENERICO, null],
    [404, "codigo_nuevo", GENERICO, null],
  ])("%i %s", (status, error, mensaje, accion) => {
    expect(errorAlCotizar(codigo(status, error))).toMatchObject({ mensaje, accion });
  });

  it.each([
    [1, "en 1 segundo."],
    [0, "en 1 segundo."],
    [45, "en 45 segundos."],
    [60, "en 1 minuto."],
    [61, "en 2 minutos."],
  ])("429 con %i s de espera", (segundos, fin) => {
    expect(errorAlCotizar(codigo(429, "limite_cotizaciones", { retryAfterSeconds: segundos }))).toMatchObject({
      mensaje: `Llegaste al límite de cotizaciones. Inténtalo de nuevo ${fin}`,
      esperaSegundos: Math.max(1, segundos),
    });
  });

  it.each([undefined, null, "30", -5])("429 con espera ilegible (%s): sin tiempo y sin bloquear", (retryAfterSeconds) => {
    expect(errorAlCotizar(codigo(429, "limite_cotizaciones", { retryAfterSeconds }))).toMatchObject({
      mensaje: "Llegaste al límite de cotizaciones. Inténtalo más tarde.",
      esperaSegundos: null,
    });
  });

  it("422, 429 y 503 dicen que la anterior se conserva solo si había una", () => {
    const CONSERVA = "Se conserva la cotización anterior.";
    for (const err of [codigo(422, "vehiculo_no_encontrado"), falla(429), codigo(503, "runt_no_disponible")]) {
      expect(errorAlCotizar(err, true)).toMatchObject({ mensaje: expect.stringContaining(CONSERVA) });
      expect(errorAlCotizar(err)).toMatchObject({ mensaje: expect.not.stringContaining(CONSERVA) });
    }
    expect(errorAlCotizar(codigo(409, "cotizacion_en_curso"), true)).toMatchObject({
      mensaje: expect.not.stringContaining(CONSERVA),
    });
  });

  it("no habilitada es informativo; el resto, error", () => {
    expect(errorAlCotizar(codigo(503, "cotizacion_no_habilitada"))).toMatchObject({ tono: "info" });
    expect(errorAlCotizar(codigo(503, "runt_no_disponible"))).toMatchObject({ tono: "error" });
  });

  it("sin respuesta o con un fallo que no es de la API, mensaje genérico", () => {
    for (const err of [new TypeError("Failed to fetch"), null, "texto", falla(500)]) {
      expect(errorAlCotizar(err)).toMatchObject({ mensaje: GENERICO, accion: null });
    }
  });
});

describe("Errores de lectura (A-16)", () => {
  it.each([
    [falla(403), "No tienes permiso para ver la cotización de este trámite.", false],
    [codigo(404, "tramite_no_encontrado"), "No encontramos este trámite.", false],
    [falla(400), "No pudimos identificar la empresa del trámite. Cierra y vuelve a abrirlo.", false],
    [falla(401), "Tu sesión expiró. Vuelve a iniciar sesión.", false],
    [falla(404), "No pudimos cargar la cotización.", true],
    [codigo(500, "codigo_nuevo"), "No pudimos cargar la cotización.", true],
    [new TypeError("Failed to fetch"), "No pudimos cargar la cotización.", true],
  ])("%#", (err, mensaje, reintentar) => expect(errorDeLectura(err)).toEqual({ mensaje, reintentar }));
});
