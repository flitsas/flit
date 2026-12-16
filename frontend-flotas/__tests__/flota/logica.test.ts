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

import { activosDeTabla, mantenimientosDeTabla, siniestrosDeTabla, valorDeCelda } from "@/lib/activos/lectura";

describe("lectura de archivos del activo", () => {
  it("lee pesos en formato colombiano y anglosajón", () => {
    expect(valorDeCelda("$1.250.000")).toBe(1250000);
    expect(valorDeCelda("1,250,000.50")).toBe(1250000.5);
    expect(valorDeCelda("abc")).toBeNull();
  });
  it("lee datos del activo por título de columna y descarta VIN inválidos", () => {
    const r = activosDeTabla(leerTabla("Placa;Marca;VIN;Kilometraje\nabc123;Renault;9FB4SRC15KM123456;45.300 km\nDEF456;Kia;123;"));
    expect(r.filas[0]).toMatchObject({ placa: "ABC123", marca: "Renault", vin: "9FB4SRC15KM123456", kilometraje: 45300 });
    expect(r.vinInvalidos).toBe(1);
  });
  it("lee mantenimientos y deduce el tipo de la descripción", () => {
    const r = mantenimientosDeTabla(leerTabla("Placa;Fecha;Trabajo;Costo\nABC123;01/03/2026;Cambio de aceite;$250.000\nABC123;02/03/2026;nada;"));
    expect(r.filas).toHaveLength(1);
    expect(r.filas[0]).toMatchObject({ tipo: "preventivo", costo: 250000, fecha: "2026-03-01" });
    expect(r.sinTipo).toBe(1);
  });
  it("lee siniestros sin tomar personas y fija la gravedad por fallecidos", () => {
    const r = siniestrosDeTabla(leerTabla("Placa;Fecha;Tipo;Fallecidos;Nombre conductor\nABC123;01/03/2026;Choque;1;Juan Perez"));
    expect(r.filas[0]).toMatchObject({ tipo: "fatalidad", fallecidos: 1 });
    expect(JSON.stringify(r.filas)).not.toContain("Juan");
  });
});

import { PASOS_RECOBRO, contratosDeTabla, referenciaDeCelda } from "@/lib/flota/contratos";

describe("contratos y recobro", () => {
  it("lee contratos por título y no toma la cédula del cliente como contrato", () => {
    const r = contratosDeTabla(leerTabla("Placa;No. Contrato;Cédula cliente;Fecha inicio;Fecha terminación\nabc123;LS-100;1032456789;01/02/2025;31/01/2028\nDEF456;;123;01/02/2025;\nGHI789;LS-3;9;01/02/2025;01/01/2025"));
    expect(r.filas).toEqual([{ placa: "ABC123", referencia: "LS-100", desde: "2025-02-01", hasta: "2028-01-31" }]);
    expect(r.incompletas).toBe(1);
    expect(r.finAntes).toBe(1);
  });
  it("sin fila de títulos no carga nada", () => {
    expect(contratosDeTabla(leerTabla("ABC123;LS-1;01/02/2025")).filas).toEqual([]);
  });
  it("quita el .0 que deja una hoja de cálculo en la referencia", () => {
    expect(referenciaDeCelda("1234.0")).toBe("1234");
  });
  it("los pasos de recobro son los mismos que en el servidor", () => {
    expect(PASOS_RECOBRO.por_cobrar).toEqual(["no_aplica", "cobrado"]);
    expect(PASOS_RECOBRO.recuperado).toEqual(["cobrado"]);
  });
});

import { categoriaDeCelda, codigoDeCelda, conductoresDeTabla } from "@/lib/flota/conductores";
import { formatoIndicador, periodosDe } from "@/lib/flota/pesv";

describe("conductores", () => {
  it("solo acepta códigos internos, nunca nombres ni documentos", () => {
    expect(codigoDeCelda(" c-014 ")).toBe("C-014");
    expect(codigoDeCelda("7.0")).toBe("7");
    expect(codigoDeCelda("1032456789")).toBeNull();
    expect(codigoDeCelda("1.032.456")).toBeNull();
    expect(codigoDeCelda("Juan Perez 1")).toBeNull();
    expect(codigoDeCelda("JUAN")).toBeNull();
    expect(categoriaDeCelda(" b 1 ")).toBe("B1");
    expect(categoriaDeCelda("Z9")).toBeNull();
  });

  it("lee asignaciones y licencias por el título de las columnas y descarta lo que parece una persona", () => {
    const x = conductoresDeTabla([
      ["Placa", "Código conductor", "Fecha inicio", "Fecha fin", "Categoría licencia", "Vencimiento licencia"],
      ["abc-123", "C-01", "2026-01-10", "", "B1", "2027-03-01"],
      ["DEF456", "1032456789", "2026-01-10", "", "", ""],
      ["GHI789", "C-02", "2026-05-01", "2026-04-01", "", ""],
      ["JKL012", "C-03", "", "", "", ""],
    ]);
    expect(x.asignaciones).toEqual([{ placa: "ABC123", conductor: "C-01", desde: "2026-01-10", hasta: null }]);
    expect(x.licencias).toEqual([{ conductor: "C-01", categoria: "B1", vence: "2027-03-01" }]);
    expect(x.descartadas).toBe(1);
    expect(x.finAntes).toBe(1);
    expect(x.incompletas).toBe(1);
  });

  it("no carga nada si no encuentra la columna del código", () => {
    const x = conductoresDeTabla([["Placa", "Nombre", "Cédula"], ["ABC123", "Ana", "123"]]);
    expect(x.asignaciones).toEqual([]);
    expect(x.columnas.conductor).toBeNull();
  });
});

describe("pesv", () => {
  it("da formato a cada unidad y los periodos de cada frecuencia", () => {
    expect(formatoIndicador(null, "%")).toBe("Sin dato");
    expect(formatoIndicador(80, "%")).toContain("80");
    expect(formatoIndicador(1500000, "$")).toContain("1.500.000");
    expect(periodosDe("anual")).toEqual([{ valor: "A", texto: "Año" }]);
    expect(periodosDe("trimestral").map((p) => p.valor)).toEqual(["T1", "T2", "T3", "T4"]);
    expect(periodosDe("mensual")).toHaveLength(12);
    expect(periodosDe("mensual")[0]).toEqual({ valor: "M01", texto: "Enero" });
  });
});
