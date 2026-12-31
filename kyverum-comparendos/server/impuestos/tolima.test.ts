import { describe, expect, it } from "vitest";
import { CONECTORES } from "./consultar";
import { leerHistorico, leerListadoTolima } from "./cundinamarca";
import { tieneConector } from "./portales";

// Forma real del listado y del histórico de Tolima (SIVER), 19/11/2026.
const td = (celdas: string[]) => `<tr>${celdas.map(c => `<td>${c}</td>`).join("")}</tr>`;
const TITULOS = td(["Vigencia", "Fecha Pago", "Valor Impuesto", "Descuentos", "Impuesto Real", "Mora Real", "Sancion Real", "Otros Descuentos", "Mora", "Sancion", "Sistematizacion", "Costas", "Compensacion", "Sub Total", "Total Pagar", "Avaluo", "Imprimir PDF", "Pago en Linea", "Pago por Cuotas"]);
const AVISO = td(["DEBE IMPRIMIR EN HOJAS TAMAÑO OFICIO !"]);
const FILA_KRP339 = td(["2026", "", "9.924.000,00", "0,00", "", "1096000", "2977000", "0", "1.096.000,00", "2.977.000,00", "0,00", "", "0,00", "13.997.000,00", "13.997.000,00", "283.536.000,00", "", "", "", ""]);
const TOTALES = (total: string) => td(["TOTALES", "9.924.000,00", "0,00", "", "", "", "0,00", "1.096.000,00", "2.977.000,00", "0,00", "0,00", "", total, total, "", ""]);
const TOTALES_CERO = td(["TOTALES", "0,00", "0,00", "0,00", "0,00", "0,00", "0,00", "0,00", "0,00", "0,00"]);

describe("impuesto de Tolima", () => {
  it("cada fila con año del listado es deuda por su «Total Pagar», con el avalúo", () => {
    const html = `<table>${TITULOS}${AVISO}${FILA_KRP339}${TOTALES("13.997.000,00")}</table>`;
    expect(leerListadoTolima(html, 2026)).toEqual([{ vigencia: 2026, valor: 13_997_000, estado: "en_mora", vence: null, avaluo: 283_536_000 }]);
  });

  it("sin filas y TOTALES en cero: al día; sin filas y TOTALES con valor: no se entendió, no se guarda", () => {
    expect(leerListadoTolima(`<table>${TITULOS}${AVISO}${TOTALES_CERO}</table>`, 2026)).toEqual([{ vigencia: 2026, valor: 0, estado: "al_dia", vence: null }]);
    expect(leerListadoTolima(`<table>${TITULOS}${AVISO}${TOTALES("13.997.000,00")}</table>`, 2026)).toBeNull();
    expect(leerListadoTolima("<table><tr><td>otra cosa</td></tr></table>", 2026)).toBeNull();
  });

  it("el histórico ignora los años listados sin pago", () => {
    const html = `<table>${td(["Vigencia", "Formulario", "Fecha", "Valor Pago", "Avaluo", "Estado Proceso", "Detalle"])}${td(["2019", "", "", "", "", "", ""])}${td(["2026", "261796637", "20-05-2026", "9.590.000", "$274.010.000", "", ""])}</table>`;
    expect(leerHistorico(html)).toEqual([{ vigencia: 2026, valor: 0, estado: "al_dia", vence: null, fechaPago: "2026-05-20", valorPagado: 9_590_000, avaluo: 274_010_000, formulario: "261796637", proceso: null }]);
  });

  it("Tolima, Cauca y Guaviare quedan con conector", () => {
    for (const dep of ["TOLIMA", "CAUCA", "GUAVIARE"]) {
      expect(tieneConector(dep)).toBe(true);
      expect(CONECTORES[dep]).toBeTypeOf("function");
    }
  });
});
