import { describe, expect, it } from "vitest";
import {
  DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS,
  OT_PROCEDURES_COLUMNS,
  otColumnToSortBy,
} from "@/lib/admin/ot-procedures-columns";

describe("ot-procedures-columns", () => {
  it("incluye VIN, placa, propietario/vendedor, comprador y gestor", () => {
    const keys = OT_PROCEDURES_COLUMNS.map((c) => c.key);
    expect(keys).toEqual(
      expect.arrayContaining(["vin", "placa", "vendedor", "comprador", "empresaGestor"]),
    );
    expect(OT_PROCEDURES_COLUMNS.find((c) => c.key === "vendedor")?.label).toBe(
      "Vendedor",
    );
  });

  it("marca como ordenables las columnas pedidas", () => {
    for (const key of ["vin", "placa", "vendedor", "comprador", "empresaGestor"]) {
      expect(OT_PROCEDURES_COLUMNS.find((c) => c.key === key)?.sortable).toBe(true);
    }
  });

  it("mapea claves UI al sortBy del API", () => {
    expect(otColumnToSortBy("fechaRadicacion")).toBe("createdAt");
    expect(otColumnToSortBy("vendedor")).toBe("vendedor");
    expect(otColumnToSortBy("placa")).toBe("placa");
  });

  it("todas las columnas arrancan visibles por defecto, salvo las exclusivas de Todos y Matrículas (HU #14744)", () => {
    expect(DEFAULT_OT_PROCEDURES_VISIBLE_COLUMNS).toEqual(
      OT_PROCEDURES_COLUMNS.filter((c) => !c.soloTodosYMatriculas && !c.opcional).map((c) => c.key),
    );
  });
});
