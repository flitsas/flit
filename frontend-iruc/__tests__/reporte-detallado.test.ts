import { describe, expect, it } from "vitest";
import { buildXlsx, bogotaClock } from "@/lib/exportar/xlsx";
import { rangoDePeriodoRapido } from "@/lib/exportar/descarga";

describe("Excel del reporte detallado", () => {
  it("genera un libro .xlsx (contenedor ZIP) con la hoja pedida", () => {
    const bytes = buildXlsx({
      name: "Reporte detallado",
      columns: [{ header: "Fecha" }, { header: "Servicio" }],
      rows: [[bogotaClock("2026-12-09T22:00:00Z"), "Consulta de ficha"]],
    });
    // Un .xlsx es un ZIP: empieza por "PK".
    expect(String.fromCharCode(bytes[0] ?? 0, bytes[1] ?? 0)).toBe("PK");
    expect(bytes.byteLength).toBeGreaterThan(200);
  });

  it("calcula periodos rápidos en fecha local", () => {
    const hoy = new Date(2026, 11, 10);
    expect(rangoDePeriodoRapido("hoy", hoy)).toEqual({ desde: "2026-12-10", hasta: "2026-12-10" });
    expect(rangoDePeriodoRapido("7dias", hoy)).toEqual({ desde: "2026-12-04", hasta: "2026-12-10" });
    expect(rangoDePeriodoRapido("todo", hoy)).toEqual({ desde: "", hasta: "" });
  });
});
