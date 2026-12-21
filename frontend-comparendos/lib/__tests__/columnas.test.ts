import { beforeEach, describe, expect, it } from "vitest";
import { claveColumnas, claveColumnasV1, COLUMNA_FIJA, guardadas, guardar, leerOcultas, migrarOcultasV1, ocultasDesde } from "@/lib/columnas";

const TODAS = ["numero", "placa", "valor", "dp"];

describe("columnas configurables de la bandeja (T2)", () => {
  it("lee solo claves válidas y nunca oculta el número", () => {
    expect(leerOcultas(JSON.stringify(["placa", "numero", "inventada", 3]), TODAS)).toEqual(["placa"]);
  });

  it("con datos dañados o vacíos no oculta nada", () => {
    expect(leerOcultas("no es json", TODAS)).toEqual([]);
    expect(leerOcultas('{"placa":true}', TODAS)).toEqual([]);
    expect(leerOcultas(null, TODAS)).toEqual([]);
  });

  it("guarda las ocultas, así una columna nueva aparece visible", () => {
    expect(ocultasDesde(["placa"], TODAS)).toEqual(["valor", "dp"]);
    expect(ocultasDesde([], TODAS)).not.toContain(COLUMNA_FIJA);
  });
});

describe("columnas que vienen ocultas (HU #13871)", () => {
  const VALIDAS = ["numero", "placa", "valor", "ventana", "activo"];
  const DEFECTO = ["ventana", "activo"];

  it("AC4: sin nada guardado, o con algo dañado, solo las ocultas por defecto", () => {
    expect(leerOcultas(null, VALIDAS, DEFECTO)).toEqual(["ventana", "activo"]);
    expect(leerOcultas("no es json", VALIDAS, DEFECTO)).toEqual(["ventana", "activo"]);
  });

  it("AC4: una preferencia de antes (lista) no las conocía: quedan ocultas junto con lo que el usuario ocultó", () => {
    expect(leerOcultas(JSON.stringify(["placa"]), VALIDAS, DEFECTO)).toEqual(["placa", "ventana", "activo"]);
  });

  it("AC4: si el usuario ya las vio y activó una, se respeta", () => {
    const guardado = JSON.stringify({ ocultas: ["activo"], conocidas: VALIDAS });
    expect(leerOcultas(guardado, VALIDAS, DEFECTO)).toEqual(["activo"]);
  });
});

describe("Frente 7: migración de una sola vez de las columnas guardadas", () => {
  const TODAS = ["numero", "placa", "valor", "ventana", "finDescuento", "plazoLegal", "etapaSimit", "activo", "cobroCoactivo"];
  const U = "u1";
  beforeEach(() => window.localStorage.clear());

  it("quita «ventana» y «finDescuento» de las ocultas de la versión 1 y respeta lo demás", () => {
    const migrado = JSON.parse(migrarOcultasV1(JSON.stringify({ ocultas: ["ventana", "finDescuento", "placa", "activo"], conocidas: TODAS }))!);
    expect(migrado.ocultas).toEqual(["placa", "activo"]);
    expect(migrado.conocidas).toEqual(TODAS);
  });

  it("entiende también el formato más viejo (una lista) y devuelve null si no hay nada que migrar", () => {
    expect(JSON.parse(migrarOcultasV1(JSON.stringify(["ventana", "valor"]))!).ocultas).toEqual(["valor"]);
    expect(migrarOcultasV1(null)).toBeNull();
    expect(migrarOcultasV1("no es json")).toBeNull();
    expect(migrarOcultasV1('{"placa":true}')).toBeNull();
  });

  it("quien guardó con la versión 1 ahora ve las dos columnas; lo migrado queda guardado con la clave nueva", () => {
    window.localStorage.setItem(claveColumnasV1(U), JSON.stringify({ ocultas: ["ventana", "finDescuento", "placa", "activo", "cobroCoactivo"], conocidas: TODAS.slice(0, 7).concat(["activo", "cobroCoactivo"]) }));
    expect(guardadas(U, TODAS)).toEqual(["placa", "activo", "cobroCoactivo"]);
    expect(window.localStorage.getItem(claveColumnas(U))).not.toBeNull();
    // Las columnas nuevas (Plazo legal, Etapa en SIMIT) también se ven.
    expect(guardadas(U, TODAS)).not.toContain("plazoLegal");
    expect(guardadas(U, TODAS)).not.toContain("etapaSimit");
  });

  it("no migra dos veces: si después las oculta a propósito, se respeta", () => {
    window.localStorage.setItem(claveColumnasV1(U), JSON.stringify({ ocultas: ["ventana"], conocidas: TODAS }));
    expect(guardadas(U, TODAS)).not.toContain("ventana");
    guardar(U, ["ventana", "placa"], TODAS);
    expect(guardadas(U, TODAS)).toEqual(expect.arrayContaining(["ventana", "placa"]));
  });

  it("sin nada guardado: solo las que vienen ocultas de fábrica (Activo y Cobro coactivo)", () => {
    expect(guardadas(U, TODAS)).toEqual(["activo", "cobroCoactivo"]);
  });

  it("la clave v2 manda: lo que haya en la v1 se ignora", () => {
    window.localStorage.setItem(claveColumnas(U), JSON.stringify({ ocultas: ["valor"], conocidas: TODAS }));
    window.localStorage.setItem(claveColumnasV1(U), JSON.stringify({ ocultas: ["ventana", "placa"], conocidas: TODAS }));
    expect(guardadas(U, TODAS)).toEqual(["valor"]);
  });
});

describe("Frente 4: «Siguiente paso» viene oculta", () => {
  it("la ve oculta quien ya tenía columnas guardadas sin conocerla, y la ve quien la activó", async () => {
    const { OCULTAS_POR_DEFECTO } = await import("@/lib/columnas");
    expect(OCULTAS_POR_DEFECTO).toContain("siguientePaso");
    const validas = ["numero", "placa", "siguientePaso"];
    const antes = JSON.stringify({ ocultas: [], conocidas: ["numero", "placa"] });
    expect(leerOcultas(antes, validas, OCULTAS_POR_DEFECTO)).toEqual(["siguientePaso"]);
    const despues = JSON.stringify({ ocultas: [], conocidas: validas });
    expect(leerOcultas(despues, validas, OCULTAS_POR_DEFECTO)).toEqual([]);
  });
});
