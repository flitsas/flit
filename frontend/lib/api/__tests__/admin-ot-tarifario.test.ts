// HU #15295 — cliente del tarifario del organismo: conserva el código y los `details` de los 422 (spec §2.4 y §6.4).
// Uso de ejemplo: await previsualizarTarifario("ot-1", 2026, archivo)
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import * as sesion from "@/lib/auth/session";
import {
  actualizarCobroAdicional,
  actualizarFilaTarifario,
  confirmarTarifario,
  corregirTotalTarifario,
  crearCobroAdicional,
  crearAnioTarifario,
  crearFilaTarifario,
  detallesError,
  guardarMarcaImpuesto,
  listarAniosTarifario,
  listarCargasTarifario,
  listarCobrosAdicionales,
  listarFilasTarifario,
  listarOpcionesTarifario,
  mensajeErrorTarifario,
  obtenerCargaTarifario,
  previsualizarTarifario,
  retirarCobroAdicional,
  retirarFilaTarifario,
} from "../admin-ot-tarifario";
import { ApiError } from "../types";

const responder = (status: number, body?: unknown) =>
  vi.stubGlobal(
    "fetch",
    vi.fn(async () => new Response(body === undefined ? "" : JSON.stringify(body), { status })),
  );
const ultima = () => {
  const [url, init] = vi.mocked(fetch).mock.calls.at(-1) as [string, RequestInit];
  return { ruta: new URL(url).pathname, init };
};
const capturar = async (p: Promise<unknown>) => p.then(() => null, (e: unknown) => e);

beforeEach(() => {
  localStorage.setItem("flit:jwt", "token-de-prueba");
});
afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("rutas del contrato", () => {
  it("años, filas e historial son GET con sesión", async () => {
    responder(200, { items: [] });
    await listarAniosTarifario();
    expect(ultima().ruta).toBe("/api/v1/admin/plataforma/company-tariff-years");
    expect((ultima().init.headers as Record<string, string>).Authorization).toBe("Bearer token-de-prueba");
    await listarFilasTarifario("ot-1", 2026);
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026");
    await listarCargasTarifario("ot-1", 2026);
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026/imports");
    expect(ultima().init.method).toBe("GET");
  });

  it("el alta de año manda { year }", async () => {
    responder(201, { id: "a", year: 2027, createdAt: "" });
    await crearAnioTarifario(2027);
    expect(ultima().init.method).toBe("POST");
    expect(ultima().init.body).toBe('{"year":2027}');
  });

  it("el preview va en multipart con el campo file y sin Content-Type propio; confirmar no lleva cuerpo", async () => {
    responder(200, {});
    await previsualizarTarifario("ot-1", 2026, new File(["x"], "t.xlsx"));
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026/imports/preview");
    expect(((ultima().init.body as FormData).get("file") as File).name).toBe("t.xlsx");
    expect(ultima().init.headers).not.toHaveProperty("Content-Type");
    await confirmarTarifario("ot-1", 2026, "l1");
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026/imports/l1/confirm");
    expect(ultima().init.body).toBeUndefined();
  });

  it("HU #15296: corregir el TOTAL es PATCH solo con totalCop y rowVersion; la marca es PUT", async () => {
    responder(200, {});
    await corregirTotalTarifario("ot-1", 2026, "f/1", { totalCop: 279000, rowVersion: 3 });
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026/rows/f%2F1");
    expect(ultima().init.method).toBe("PATCH");
    expect(ultima().init.body).toBe('{"totalCop":279000,"rowVersion":3}');
    await guardarMarcaImpuesto("ot-1", 2026, true);
    expect(ultima().ruta).toBe("/api/v1/admin/transit-offices/ot-1/tariffs/2026/settings");
    expect(ultima().init.method).toBe("PUT");
    expect(ultima().init.body).toBe('{"chargesTaxOrSemaforizacion":true}');
  });
});

describe("HU #15318 — cobros adicionales y detalle de la carga", () => {
  const BASE = "/api/v1/admin/transit-offices/ot-1/tariffs/2026";
  const datos = {
    concept: "Sistematización", applies: "SI", valueType: "FIJO", proceduresText: null, vehicleTariffClassId: null,
    amountCop: 100, rate: null, observation: null,
  } as const;

  it("GET, POST y PUT de cobros y GET del detalle usan las rutas del contrato", async () => {
    responder(200, { items: [] });
    await listarCobrosAdicionales("ot-1", 2026);
    expect([ultima().init.method, ultima().ruta]).toEqual(["GET", `${BASE}/additional-charges`]);
    await crearCobroAdicional("ot-1", 2026, datos);
    expect([ultima().init.method, ultima().ruta]).toEqual(["POST", `${BASE}/additional-charges`]);
    expect(JSON.parse(String(ultima().init.body))).toEqual(datos);
    await actualizarCobroAdicional("ot-1", 2026, "c/1", { ...datos, rowVersion: 4 });
    expect([ultima().init.method, ultima().ruta]).toEqual(["PUT", `${BASE}/additional-charges/c%2F1`]);
    expect(JSON.parse(String(ultima().init.body))).toEqual({ ...datos, rowVersion: 4 });
    await obtenerCargaTarifario("ot-1", 2026, "l/1");
    expect([ultima().init.method, ultima().ruta]).toEqual(["GET", `${BASE}/imports/l%2F1`]);
  });

  it("retirar manda rowVersion en la consulta y admite el 204 sin cuerpo", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => new Response(null, { status: 204 })));
    await expect(retirarCobroAdicional("ot-1", 2026, "c1", 4)).resolves.toBeUndefined();
    const [url, init] = vi.mocked(fetch).mock.calls[0] as [string, RequestInit];
    expect(init.method).toBe("DELETE");
    expect(new URL(url).pathname + new URL(url).search).toBe(`${BASE}/additional-charges/c1?rowVersion=4`);
    expect(init.body).toBeUndefined();
  });
});

describe("HU #15319 — filas a mano", () => {
  const FILAS = "/api/v1/admin/transit-offices/ot-1/tariffs/2026/rows";
  const datos = {
    templateProcedureCode: "TRASPASO", procedureName: null, variant: null, vehicleTariffClassId: "c1", documentName: null,
    flitTypeRaw: "TRASPASO_STANDARD", organismRightsCop: 0, ministryRightsCop: null, runtRightsCop: null, cuplCop: null,
    licenseOrPlateCop: null, plateSpeciesCop: null, plateIssueCop: null, provisionalPermitCop: null, taxiStickersCop: null,
    operationCardCop: null, totalCop: null, sourcePage: null, observation: null,
  };

  it("opciones, crear, editar y retirar usan las rutas del contrato; los vacíos viajan como null y el 0 como 0", async () => {
    responder(200, {});
    await listarOpcionesTarifario();
    expect([ultima().init.method, ultima().ruta]).toEqual(["GET", "/api/v1/admin/plataforma/ot-tariff-options"]);
    await crearFilaTarifario("ot-1", 2026, datos);
    expect([ultima().init.method, ultima().ruta]).toEqual(["POST", FILAS]);
    expect(JSON.parse(String(ultima().init.body))).toEqual(datos);
    await actualizarFilaTarifario("ot-1", 2026, "f/1", { ...datos, rowVersion: 4 });
    expect([ultima().init.method, ultima().ruta]).toEqual(["PUT", `${FILAS}/f%2F1`]);
    expect(JSON.parse(String(ultima().init.body))).toEqual({ ...datos, rowVersion: 4 });
    vi.stubGlobal("fetch", vi.fn(async () => new Response(null, { status: 204 })));
    await expect(retirarFilaTarifario("ot-1", 2026, "f/1", 4)).resolves.toBeUndefined();
    const [url, init] = vi.mocked(fetch).mock.calls[0] as [string, RequestInit];
    expect([init.method, new URL(url).pathname + new URL(url).search]).toEqual(["DELETE", `${FILAS}/f%2F1?rowVersion=4`]);
  });
});

describe("A-8 — cada código tiene su texto, también con 422", () => {
  const GENERICO = "No se pudo completar la carga. Inténtalo de nuevo.";
  it.each([
    ["archivo_requerido", "Elige un archivo Excel para previsualizar."],
    ["archivo_invalido", "No se pudo leer el archivo como tarifario. Revisa que tenga la hoja Tarifas con los 21 encabezados de la plantilla, y el código y el año del organismo."],
    ["codigo_ot_no_coincide", "El código del organismo que trae el archivo no es el de este organismo."],
    ["anio_no_coincide", "El año del archivo no coincide con el año seleccionado."],
    ["codigo_tramite_desconocido", "El archivo trae un código de trámite que FLIT no reconoce."],
    ["clase_desconocida", "El archivo trae una clase que no está en el catálogo. Revisa Plataforma, Clases de tarifario."],
    ["grano_duplicado", "El archivo repite la misma combinación de trámite, variante y clase."],
    ["conflicto_concurrencia", "Otra persona cambió este tarifario al mismo tiempo. Vuelve a previsualizar el archivo."],
    ["anio_invalido", "El año tarifario no es válido."],
    ["anio_no_encontrado", "Ese año tarifario ya no existe. Elige otro."],
    ["organismo_no_encontrado", "No se encontró el organismo."],
    ["archivo_sin_filas", "El archivo no trae filas de tarifas."],
    ["celda_invalida", "Hay celdas que no se pueden leer. Corrígelas y vuelve a subir el archivo."],
    ["tipo_flit_duplicado", "Dos filas base usan el mismo tipo de trámite y la misma clase."],
    ["limite_filas", "El archivo supera las 2.000 filas."],
    ["hoja_organismo_incompleta", "Completa el código del organismo y el año en la hoja Organismo."],
    ["cobro_duplicado", "Un cobro adicional está repetido."],
    ["lote_obsoleto", "El tarifario cambió después de esta vista previa. Vuelve a previsualizar el archivo."],
    ["importacion_no_pendiente", "Esta vista previa ya no se puede confirmar."],
    ["importacion_no_encontrada", "No se encontró esa carga."],
  ])("%s", async (codigo, texto) => {
    responder(422, { error: codigo });
    const err = await capturar(previsualizarTarifario("ot-1", 2026, new File(["x"], "t.xlsx")));
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).status).toBe(422);
    expect((err as ApiError).message).not.toContain(codigo);
    expect(mensajeErrorTarifario(err, GENERICO)).toBe(texto);
  });

  it("código desconocido, 500 sin cuerpo y red caen al texto genérico; ningún código llega a la pantalla", async () => {
    for (const [status, body] of [[422, { error: "codigo_nuevo" }], [422, { error: "constructor" }], [500, undefined]] as const) {
      responder(status, body);
      expect(mensajeErrorTarifario(await capturar(listarFilasTarifario("ot-1", 2026)), GENERICO)).toBe(GENERICO);
    }
    vi.stubGlobal("fetch", vi.fn(async () => Promise.reject(new TypeError("Failed to fetch"))));
    const err = await capturar(listarFilasTarifario("ot-1", 2026));
    expect((err as ApiError).status).toBe(0);
    expect(mensajeErrorTarifario(err, GENERICO)).toBe(GENERICO);
  });

  it("403 sin cuerpo da el texto de permiso", async () => {
    responder(403);
    expect(mensajeErrorTarifario(await capturar(listarFilasTarifario("ot-1", 2026)), GENERICO)).toBe(
      "No tienes permiso para administrar el tarifario de este organismo.",
    );
  });
});

describe("sesión", () => {
  it("401 actor_requerido no cierra la sesión del navegador y tiene su propio texto", async () => {
    const vencida = vi.spyOn(sesion, "emitSessionExpired").mockImplementation(() => undefined);
    responder(401, { error: "actor_requerido" });
    const err = await capturar(confirmarTarifario("ot-1", 2026, "l1"));
    expect(mensajeErrorTarifario(err, "x")).toBe("No pudimos identificar tu usuario. Cierra sesión, vuelve a entrar e inténtalo de nuevo.");
    expect(vencida).not.toHaveBeenCalled();
    expect(localStorage.getItem("flit:jwt")).toBe("token-de-prueba");
  });

  it("401 SESSION_EXPIRED avisa a la app, como apiFetch", async () => {
    const vencida = vi.spyOn(sesion, "emitSessionExpired").mockImplementation(() => undefined);
    responder(401, { code: "SESSION_EXPIRED", reason: "idle" });
    await capturar(listarFilasTarifario("ot-1", 2026));
    expect(vencida).toHaveBeenCalledWith("idle");
  });

  it("una petición cancelada conserva el AbortError", async () => {
    vi.stubGlobal("fetch", vi.fn(async () => Promise.reject(new DOMException("x", "AbortError"))));
    expect(await capturar(listarFilasTarifario("ot-1", 2026))).toMatchObject({ name: "AbortError" });
  });
});

describe("A-9 — detalle por celda", () => {
  it("lee details y descarta lo que no es un objeto", () => {
    const d = { sheet: "Tarifas", row: 12, column: "G", reason: "con_centavos" };
    expect(detallesError(new ApiError(422, "x", { error: "celda_invalida", details: [d, null, "x"] }))).toEqual([d]);
  });

  it("sin details, o con un error de otro tipo, devuelve una lista vacía", () => {
    expect(detallesError(new ApiError(422, "x", { error: "celda_invalida" }))).toEqual([]);
    expect(detallesError(new ApiError(500, "x"))).toEqual([]);
    expect(detallesError(new Error("x"))).toEqual([]);
  });
});
