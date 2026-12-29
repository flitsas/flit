// HU #15295 — columnas del tarifario: una sola definición para la tabla y el detalle por celda (spec §7).
// Uso de ejemplo: COLUMNAS_TARIFARIO.find((c) => c.letra === "Q")?.texto(fila)
import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { COLUMNAS_TARIFARIO, recuentoFilas, tipoNoReconocido } from "../columnas-tarifario";
import type { OtTariffRow } from "@/lib/api/admin-ot-tarifario";
import { fila } from "./servidor-tarifario";

const col = (letra: string) => COLUMNAS_TARIFARIO.find((c) => c.letra === letra)!;
const celda = (letra: string, f: OtTariffRow) => {
  const { container, unmount } = render(<div>{col(letra).celda(f)}</div>);
  const texto = (container.textContent ?? "").replace(/\s+/g, " ").trim();
  unmount();
  return texto;
};

describe("A-15 — las 21 columnas de la plantilla, en orden", () => {
  it("letras A a U y encabezados", () => {
    expect(COLUMNAS_TARIFARIO.map((c) => c.letra).join("")).toBe("ABCDEFGHIJKLMNOPQRSTU");
    expect(COLUMNAS_TARIFARIO.map((c) => c.encabezado)).toEqual([
      "CÓDIGO TRÁMITE", "TRÁMITE", "VARIANTE", "CLASE", "NOMBRE EN EL DOCUMENTO", "TIPO EN FLIT",
      "DERECHOS DEL ORGANISMO", "DERECHOS MINISTERIO", "DERECHOS RUNT", "CUPL (MINISTERIO + RUNT EN UN COBRO)",
      "LICENCIA, TARJETA O LÁMINA", "ESPECIE VENAL PLACA", "EXPEDICIÓN DE PLACA", "PERMISO PROVISIONAL SIN PLACA",
      "AUTOADHESIVOS (TAXI)", "TARJETA DE OPERACIÓN", "TOTAL", "SUMA DE CONCEPTOS", "CONTROL", "PÁGINA", "OBSERVACIÓN",
    ]);
  });

  it("CR-3: cada columna pinta su propio campo", () => {
    const f = fila({
      templateProcedureCode: "COD-A", procedureName: "Nombre B", variant: "Variante C", vehicleClassCode: "CLASE-D",
      documentName: "Documento E", flitTypeRaw: "TIPO-F", organismRightsCop: 101, ministryRightsCop: 102,
      runtRightsCop: 103, cuplCop: 104, licenseOrPlateCop: 105, plateSpeciesCop: 106, plateIssueCop: 107,
      provisionalPermitCop: 108, taxiStickersCop: 109, operationCardCop: 110, totalCop: 111, conceptsSumCop: 112,
      controlStatus: "REVISAR", sourcePage: "Página T", observation: "Observación U",
    });
    expect(COLUMNAS_TARIFARIO.map((c) => celda(c.letra, f))).toEqual([
      "COD-A", "Nombre B", "Variante CNo se cotiza", "CLASE-D", "Documento E", "TIPO-F",
      "$ 101", "$ 102", "$ 103", "$ 104", "$ 105", "$ 106", "$ 107", "$ 108", "$ 109", "$ 110", "$ 111", "$ 112",
      "REVISAR", "Página T", "Observación U",
    ]);
  });

  it("G a R van a la derecha y el resto a la izquierda", () => {
    expect(COLUMNAS_TARIFARIO.filter((c) => c.alineacion === "right").map((c) => c.letra).join("")).toBe("GHIJKLMNOPQR");
  });
});

describe("A-16 — valores vacíos", () => {
  it("concepto null es NO APLICA y concepto 0 es $ 0", () => {
    expect(celda("G", fila({ organismRightsCop: null }))).toBe("NO APLICA");
    expect(celda("G", fila({ organismRightsCop: 0 }))).toBe("$ 0");
    expect(celda("G", fila())).toBe("$ 100.000");
  });
  it("TOTAL 0 es $ 0; TOTAL y SUMA null son —", () => {
    expect(celda("Q", fila({ totalCop: 0 }))).toBe("$ 0");
    expect(celda("Q", fila({ totalCop: null }))).toBe("—");
    expect(celda("R", fila({ conceptsSumCop: null }))).toBe("—");
  });
  it("los textos opcionales vacíos son —", () => {
    const f = fila({ procedureName: null, documentName: "", sourcePage: null, observation: null });
    for (const letra of "BETU") expect(celda(letra, f)).toBe("—");
  });
});

describe("variante, tipo FLIT y CONTROL", () => {
  it("sin variante dice Fila base; con variante, el texto y No se cotiza", () => {
    expect(celda("C", fila())).toBe("Fila base");
    expect(celda("C", fila({ variant: "Bloque 2 PDF" }))).toBe("Bloque 2 PDFNo se cotiza");
    expect(col("C").texto(fila())).toBe("Fila base");
  });

  it("tipo activo, SIN TIPO ACTIVO, VARIANTE y no reconocido", () => {
    expect(celda("F", fila())).toBe("TRASPASO_STANDARD");
    expect(celda("F", fila({ flitTypeRaw: "VARIANTE", procedureTypeId: null }))).toBe("VARIANTE");
    expect(celda("F", fila({ flitTypeRaw: "RARO", procedureTypeId: null }))).toBe("RARONo reconocido");
    render(<>{col("F").celda(fila({ flitTypeRaw: "SIN TIPO ACTIVO", procedureTypeId: null }))}</>);
    expect(screen.getByRole("status")).toHaveAttribute("data-tono", "warning");
  });

  it("flitTypeRecognized manda si llega", () => {
    expect(tipoNoReconocido(fila({ flitTypeRecognized: false }))).toBe(true);
    expect(tipoNoReconocido(fila({ flitTypeRecognized: true, procedureTypeId: null }))).toBe(false);
  });

  it.each([
    ["OK", "success"], ["SIN DESGLOSE", "info"], ["TOTAL EN CERO", "warning"], ["REVISAR", "warning"],
    ["FALTA TOTAL", "danger"], ["OTRO ESTADO", "neutral"],
  ])("CONTROL %s con tono %s y su texto", (controlStatus, tono) => {
    render(<>{col("S").celda(fila({ controlStatus }))}</>);
    expect(screen.getByRole("status")).toHaveTextContent(controlStatus);
    expect(screen.getByRole("status")).toHaveAttribute("data-tono", tono);
  });
});

describe("recuento", () => {
  it("cuenta todas las filas del año", () => {
    const filas = [
      fila(),
      fila({ flitTypeRaw: "SIN TIPO ACTIVO", procedureTypeId: null, totalCop: 0 }),
      fila({ variant: "X", flitTypeRaw: "VARIANTE", totalCop: null }),
    ];
    expect(recuentoFilas(filas)).toBe("3 filas vigentes · 1 SIN TIPO ACTIVO · 1 con variante · 2 sin TOTAL (cero o vacío)");
  });
  it("usa el singular con una fila", () => {
    expect(recuentoFilas([fila()])).toBe("1 fila vigente · 0 SIN TIPO ACTIVO · 0 con variante · 0 sin TOTAL (cero o vacío)");
  });
});
