import { describe, expect, it } from "vitest";
import { leerDeclaraciones, leerRelacionDePagos, unirCordoba } from "./cordoba";

// Forma real de la relación de pagos y de las declaraciones de IUS547 (13/11/2026).
const PDF = `                 RELACIÓN DE PAGOS
PLACA: IUS547      MARCA: NISSAN
MODELO: 2018
      Vigencia               Capital                  Int. Mora        Descuento              Total Pagado           Saldo Total
        2025                1.938.000                    0               291.000               1.647.000                  0
        2026                1.783.000                    0               267.000               1.516.000                  0
        2027                1.800.000                 50.000                   0                       0          1.850.000
       Total                 5.521.000                50.000              558.000               3.163.000          1.850.000`;
const HTML = `<table><tr><th>PREIMPRESO</th><th>VIGENCIA</th><th>PERIODO</th><th>TIPO DECLARACION</th><th>BANCO</th><th>FECHA</th></tr>
<tr><td>2026032286</td><td>2026</td><td>1</td><td>DECLARACION INICIAL</td><td>BANCO DE OCCIDENTE</td><td>12/02/2026</td></tr>
<tr><td>2025023475</td><td>2025</td><td>1</td><td>DECLARACION INICIAL</td><td>BANCO DAVIVIENDA</td><td>24/02/2025</td></tr></table>`;

describe("impuesto de Córdoba", () => {
  it("une la relación de pagos con las declaraciones", () => {
    const pagos = leerRelacionDePagos(PDF)!;
    expect(pagos).toEqual([{ vigencia: 2025, pagado: 1_647_000, saldo: 0 }, { vigencia: 2026, pagado: 1_516_000, saldo: 0 }, { vigencia: 2027, pagado: 0, saldo: 1_850_000 }]);
    expect(unirCordoba(pagos, leerDeclaraciones(HTML))).toEqual([
      { vigencia: 2027, valor: 1_850_000, estado: "en_mora", vence: null, fechaPago: null, valorPagado: null, avaluo: null, formulario: null, proceso: null },
      { vigencia: 2026, valor: 0, estado: "al_dia", vence: null, fechaPago: "2026-02-12", valorPagado: 1_516_000, avaluo: null, formulario: "2026032286", proceso: null },
      { vigencia: 2025, valor: 0, estado: "al_dia", vence: null, fechaPago: "2025-02-24", valorPagado: 1_647_000, avaluo: null, formulario: "2025023475", proceso: null },
    ]);
    expect(leerRelacionDePagos("otra cosa")).toBeNull();
  });
});
