import { describe, expect, it } from "vitest";
import { csvDesde, sufijoFecha } from "@/lib/exportar/csv";
import { filtrarFilas } from "@/lib/tablas/filtrar-filas";

type Fila = { servicio: string; usuario: string; resultado: string; fecha: string };

const FILAS: Fila[] = [
  { servicio: "Consulta de ficha", usuario: "Ana Pérez", resultado: "Exitosa", fecha: "2026-12-01" },
  { servicio: "Consulta de placa", usuario: "Luis; Gómez", resultado: "Fallida", fecha: "2026-12-05" },
  { servicio: "Consulta de ficha", usuario: "Marta \"M\"", resultado: "Exitosa", fecha: "2026-12-09" },
];

const COLUMNAS = [
  { titulo: "Servicio", valor: (f: Fila) => f.servicio },
  { titulo: "Quién consultó", valor: (f: Fila) => f.usuario },
  { titulo: "Resultado", valor: (f: Fila) => f.resultado },
];

describe("csvDesde", () => {
  it("separa con punto y coma, pone encabezado y entrecomilla los valores con ; comillas o saltos", () => {
    const csv = csvDesde(COLUMNAS, FILAS.slice(1));
    expect(csv.split("\r\n")).toEqual([
      "Servicio;Quién consultó;Resultado",
      'Consulta de placa;"Luis; Gómez";Fallida',
      'Consulta de ficha;"Marta ""M""";Exitosa',
    ]);
  });

  it("deja vacíos los valores nulos", () => {
    const csv = csvDesde([{ titulo: "X", valor: () => null }], [{}]);
    expect(csv).toBe("X\r\n");
  });
});

describe("sufijoFecha", () => {
  it("usa la fecha local en formato yyyy-mm-dd", () => {
    expect(sufijoFecha(new Date(2026, 11, 10, 23, 30))).toBe("2026-12-10");
  });
});

describe("exportación con filtros aplicados", () => {
  it("exporta solo las filas que pasan el filtro de columna", () => {
    const visibles = filtrarFilas(FILAS, [{ columnaId: "resultado", tipo: "seleccion", valores: ["Exitosa"] }], "", {
      columnas: { resultado: (f: Fila) => f.resultado },
    });
    expect(visibles).toHaveLength(2);
    expect(csvDesde(COLUMNAS, visibles).split("\r\n")).toHaveLength(3);
  });
});

describe("csvDesde: inyección de fórmulas", () => {
  it("prefija ' al texto que empieza por = + - @ tab o retorno, sin tocar números", () => {
    const col = [{ titulo: "X", valor: (v: string | number) => v }];
    const csv = csvDesde(col, ["=SUMA(A1)", "+57", "-1+2", "@cmd", "\tx", "normal", -5, 0]).split("\r\n");
    expect(csv.slice(1)).toEqual(["'=SUMA(A1)", "'+57", "'-1+2", "'@cmd", "'\tx", "normal", "-5", "0"]);
  });
});
