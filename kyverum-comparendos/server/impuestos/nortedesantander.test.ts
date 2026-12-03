import { describe, expect, it } from "vitest";
import { leerPagos } from "./nortedesantander";

describe("impuesto de Norte de Santander", () => {
  it("lee pagos con la forma real del portal (PQR744)", () => {
    expect(leerPagos([
      { Recibo: "202554854055", Fecha: "/Date(1759813200000)/", Vigencia: "2025", Pago: 272804, Facturado: 225354, Pagado: 272804, Avaluo: 45070865, ValorImpuestoPagado: 225354 },
      { Recibo: "202654240046", Fecha: "/Date(1770786000000)/", Vigencia: "2026", Pago: 540850, Facturado: 676062, Pagado: 676062, Avaluo: 45070865, ValorImpuestoPagado: 676062 },
    ])).toEqual([
      { vigencia: 2026, valor: 0, estado: "al_dia", vence: null, fechaPago: "2026-02-11", valorPagado: 540850, avaluo: 45070865, formulario: "202654240046", proceso: null },
      { vigencia: 2025, valor: 0, estado: "al_dia", vence: null, fechaPago: "2025-10-07", valorPagado: 272804, avaluo: 45070865, formulario: "202554854055", proceso: null },
    ]);
  });

  it("marca la deuda: sin pagar, sin liquidar y abonado", () => {
    const v = leerPagos([
      { Recibo: "SIN PAGAR", Vigencia: "2026", Pago: 0, Facturado: 800000, Pagado: 0, Avaluo: 50000000 },
      { Recibo: "SIN LIQUIDAR", Vigencia: "2025", Pago: 0, Facturado: 0, Pagado: 0 },
      { Recibo: "2024001", Fecha: "/Date(1717218000000)/", Vigencia: "2024", Pago: 300000, Facturado: 700000, Pagado: 300000 },
    ]);
    expect(v.map(x => [x.vigencia, x.estado, x.valor])).toEqual([[2026, "en_mora", 800000], [2025, "en_mora", null], [2024, "en_mora", 400000]]);
    expect(leerPagos([])).toEqual([]);
  });
});
