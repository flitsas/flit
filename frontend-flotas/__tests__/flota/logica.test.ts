import { describe, expect, it } from "vitest";
import { leerTabla } from "@/lib/flota/csv";
import { esPlaca, leerPlacas } from "@/lib/flota/placas";
import { estadoVencimiento, fechaDeCelda, textoVencimiento, vencimientosDeTabla } from "@/lib/flota/vencimientos";

describe("placas", () => {
  it("une 'DEF-456' y 'ghi 789', no repite y avisa de los descartes", () => {
    const r = leerPlacas("abc-123, DEF 456\nghi 789 ABC123 hola ENE24");
    expect(r.placas).toEqual(["ABC123", "DEF456", "GHI789"]);
    expect(r.repetidas).toBe(1);
    expect(r.descartes).toEqual(["HOLA", "ENE24"]);
  });
  it("rechaza abreviaturas con forma de placa", () => {
    expect(esPlaca("RTM24")).toBe(false);
    expect(esPlaca("ABC12D")).toBe(true);
  });
});

describe("vencimientos", () => {
  it("clasifica por días, con aviso a 30", () => {
    expect(estadoVencimiento("2026-12-15", "2026-12-16")).toEqual({ clave: "vencido", dias: -1 });
    expect(estadoVencimiento("2027-01-15", "2026-12-16").clave).toBe("por_vencer");
    expect(estadoVencimiento("2027-01-16", "2026-12-16").clave).toBe("vigente");
    expect(estadoVencimiento(null, "2026-12-16").clave).toBe("sin_dato");
    expect(textoVencimiento({ clave: "vencido", dias: -1 })).toBe("Venció ayer");
  });
  it("lee fechas ISO, d/m/a, con mes escrito y serie de hoja de cálculo", () => {
    expect(fechaDeCelda("2027-03-01")).toBe("2027-03-01");
    expect(fechaDeCelda("1/3/2027")).toBe("2027-03-01");
    expect(fechaDeCelda("12 ENE 2027")).toBe("2027-01-12");
    expect(fechaDeCelda("46000")).toBe("2025-12-09");
    expect(fechaDeCelda("31/02/2027")).toBeNull();
    expect(fechaDeCelda("01/01/99")).toBeNull();
  });
  it("reconoce las columnas por su título y cuenta lo descartado", () => {
    const tabla = leerTabla("Placa;Vence SOAT;Tecnomecánica\nabc-123;01/03/2027;2027-04-01\nDEF456;pendiente;\nGHI789;;");
    const r = vencimientosDeTabla(tabla);
    expect(r.filas).toEqual([{ placa: "ABC123", soat: "2027-03-01", rtm: "2027-04-01" }]);
    expect(r.fechasInvalidas).toBe(1);
    expect(r.sinFecha).toBe(2);
  });
});

describe("leerTabla", () => {
  it("detecta el separador y respeta las comillas", () => {
    expect(leerTabla('a,b\n"x,1",y\n')).toEqual([["a", "b"], ["x,1", "y"]]);
  });
});
