import { describe, expect, it } from "vitest";
import { comparendoColumns, etiquetaEstado } from "@/components/consultas-personalizadas/comparendo-columns";
import type { ComparendoQueryRow } from "@/lib/api/consultas-personalizadas";

// Frente 7: la consulta de comparendos suma «Etapa en SIMIT» y «Número de resolución».
describe("columnas de la consulta: etapa en SIMIT", () => {
  const cols = comparendoColumns([], { conEmpresa: false });
  const fila = { etapaSimit: "CobroCoactivo", numeroResolucion: "R-2026-77" } as ComparendoQueryRow;

  it("existen, con su nombre de negocio; la etapa abre por defecto (HU #15220) y la resolución no", () => {
    const etapa = cols.find((c) => c.id === "etapaSimit")!;
    const resolucion = cols.find((c) => c.id === "numeroResolucion")!;
    expect(etapa.label).toBe("Etapa en SIMIT");
    expect(resolucion.label).toBe("Número de resolución");
    expect(etapa.defaultVisible).toBe(true);
    expect(resolucion.defaultVisible).toBe(false);
    expect(etapa.value(fila)).toBe("Cobro coactivo");
    expect(resolucion.value(fila)).toBe("R-2026-77");
  });

  it("sin dato dicen «—» en pantalla y vacío en el Excel, nunca el identificador crudo", () => {
    const vacia = { etapaSimit: null, numeroResolucion: null } as ComparendoQueryRow;
    for (const id of ["etapaSimit", "numeroResolucion"]) {
      const c = cols.find((x) => x.id === id)!;
      expect(c.value(vacia)).toBe("—");
      expect(c.raw?.(vacia)).toBeNull();
    }
    expect(etiquetaEstado("etapaSimit", "Multa", [])).toBe("Multa");
  });
});
