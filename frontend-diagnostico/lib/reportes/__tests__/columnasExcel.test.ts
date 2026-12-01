import { afterEach, describe, expect, it, vi } from "vitest";
import { urlExcelLote } from "@/lib/reportes/api";
import {
  codigosDe,
  guardarPreferenciaColumnas,
  gruposDelLote,
  leerPreferenciaColumnas,
  type GrupoColumnasExcel,
} from "@/lib/reportes/columnasExcel";
import { ID, llamadas, simularApi } from "@/lib/tablero/__tests__/datos";

// Uso de ejemplo: const pref = await leerPreferenciaColumnas(); const grupos = gruposDelLote(pref.catalogo, grilla.columnas);
// await guardarPreferenciaColumnas(seleccion); descargarArchivo(urlExcelLote(id, visiblesMarcadas), porDefecto).
// HU #14814 (contrato F#14804 §2 y §5): GET/PUT /preferencias/excel-columnas y ?columnas=a,b en el Excel del lote.

afterEach(() => vi.unstubAllGlobals());

const catalogo: GrupoColumnasExcel[] = [
  { grupo: "FIJAS", titulo: "Datos del vehículo", columnas: [{ codigo: "placa", titulo: "Placa" }] },
  { grupo: "RUNT", titulo: "RUNT vehículo", columnas: [{ codigo: "runt.estado", titulo: "Estado" }] },
  { grupo: "AVALUO", titulo: "Avalúo comercial", columnas: [{ codigo: "avaluo.estado", titulo: "Estado" }] },
  { grupo: "SIMIT_LOCATARIO", titulo: "SIMIT locatario", columnas: [{ codigo: "simit_locatario.estado", titulo: "Estado" }] },
  { grupo: "SIN_FUENTE", titulo: "Otros", columnas: [{ codigo: "otros.numero_serie", titulo: "Número de serie" }] },
];

describe("urlExcelLote — parámetro columnas (contrato §3/§5)", () => {
  it("sin columnas: la ruta de siempre, sin parámetro", () => {
    expect(urlExcelLote(ID)).toBe(`/api/v1/diagnostico/diagnosticos/${ID}/excel`);
  });

  it("con columnas: ?columnas=a,b separadas por coma, en el orden dado", () => {
    expect(urlExcelLote(ID, ["placa", "runt.marca"])).toBe(`/api/v1/diagnostico/diagnosticos/${ID}/excel?columnas=placa,runt.marca`);
  });
});

describe("gruposDelLote — solo FIJAS, SIN_FUENTE y las fuentes del alcance del lote", () => {
  it("filtra por grilla.columnas (por_vehiculo ∪ por_propietario ∪ por_locatario) y conserva el orden del catálogo", () => {
    const grupos = gruposDelLote(catalogo, { por_vehiculo: ["RUNT"], por_propietario: [], por_locatario: ["SIMIT_LOCATARIO"] });
    expect(grupos.map((g) => g.grupo)).toEqual(["FIJAS", "RUNT", "SIMIT_LOCATARIO", "SIN_FUENTE"]);
  });

  it("un lote sin fuentes deja solo los fijos y «Otros»", () => {
    expect(gruposDelLote(catalogo, { por_vehiculo: [], por_propietario: [], por_locatario: [] }).map((g) => g.grupo)).toEqual(["FIJAS", "SIN_FUENTE"]);
  });

  it("codigosDe aplana los códigos en orden de catálogo", () => {
    expect(codigosDe(catalogo)).toEqual(["placa", "runt.estado", "avaluo.estado", "simit_locatario.estado", "otros.numero_serie"]);
  });
});

describe("Cliente de la preferencia (contrato §2)", () => {
  it("GET /preferencias/excel-columnas devuelve la preferencia", async () => {
    const pref = { guardada: false, columnas: ["placa"], actualizada_en: null, catalogo };
    const api = simularApi({ "GET /preferencias/excel-columnas": () => Response.json(pref) });
    await expect(leerPreferenciaColumnas()).resolves.toEqual(pref);
    expect(llamadas(api, "GET", "/preferencias/excel-columnas")).toHaveLength(1);
  });

  it("PUT /preferencias/excel-columnas envía { columnas }", async () => {
    const api = simularApi({
      "PUT /preferencias/excel-columnas": (_u, init) => Response.json({ guardada: true, columnas: JSON.parse(String(init?.body)).columnas, actualizada_en: "2026-12-01T14:30:00Z", catalogo }),
    });
    await guardarPreferenciaColumnas(["placa", "runt.estado"]);
    const [[, init]] = llamadas(api, "PUT", "/preferencias/excel-columnas") as [[string, RequestInit]];
    expect(JSON.parse(String(init.body))).toEqual({ columnas: ["placa", "runt.estado"] });
  });

  it("un 500 del PUT se propaga como error", async () => {
    simularApi({ "PUT /preferencias/excel-columnas": () => Response.json({ error: "x" }, { status: 500 }) });
    await expect(guardarPreferenciaColumnas(["placa"])).rejects.toBeInstanceOf(Error);
  });
});
