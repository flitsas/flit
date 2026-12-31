import { describe, expect, it, vi } from "vitest";

vi.mock("./capsolver", () => ({ resolverTurnstile: vi.fn(async () => "token"), capsolverConfigurado: () => true }));
const { responder } = await import("./antioquia");
const { leerValle } = await import("./valle");

describe("impuesto del Valle del Cauca", () => {
  it("elige el organismo completo aunque también esté el municipio suelto", () => {
    const cuestionario = {
      preguntaModelo: { opcionesPregunta: ["2017", "2024"] },
      preguntaOrganismoTransito: { opcionesPregunta: ["PALMIRA (VALLE DEL CAUCA)", "STRIA TTOyTTE PALMIRA (VALLE DEL CAUCA)", "STRIA TTOyTTE YUMBO (VALLE DEL CAUCA)"] },
      preguntaNombrePropietario: { opcionesPregunta: ["PERSONA FICTICIA", "BANCOLOMBIA SA   "] },
    };
    expect(responder(cuestionario, { modelo: 2024, organismo: "STRIA TTOyTTE PALMIRA", propietario: "BANCOLOMBIA S.A." }))
      .toEqual({ respuestaModelo: "2024", respuestaOrganismoTransito: "STRIA TTOyTTE PALMIRA (VALLE DEL CAUCA)", respuestaNombrePropietario: "BANCOLOMBIA SA   " });
  });

  it("lee pagos (forma real de LQM344), deudas y cobro", () => {
    const detalle = { listaDetallePago: [
      { vigencia: 2023, formularioLiquidacion: "76532686650", avaluo: 125373798, totalPago: 3674100, fechaPago: "28/03/2023", pagoAnulado: null, fechaAnulacion: null },
      { vigencia: 2024, formularioLiquidacion: "X", avaluo: 1, totalPago: 9, fechaPago: "01/02/2024", fechaAnulacion: "02/02/2024" },
    ], listProcesosFiscales: [{ vigencia: 2022, descripcionProcesoFiscal: "Cobro coactivo" }] };
    expect(leerValle({ listEstadoCuenta: [{ listVigenciasAdeudadas: [] }] }, detalle)).toEqual([
      { vigencia: 2023, valor: 0, estado: "al_dia", vence: null, proceso: null, valorPagado: 3674100, fechaPago: "2023-03-28", avaluo: 125373798, formulario: "76532686650" },
    ]);
    const conDeuda = leerValle({ listEstadoCuenta: [{ listVigenciasAdeudadas: [{ vigencia: 2024 }, { vigencia: "2022", totalPagar: 900000 }] }] }, detalle);
    expect(conDeuda.map(v => [v.vigencia, v.estado, v.valor, v.proceso])).toEqual([[2024, "en_mora", null, null], [2023, "al_dia", 0, null], [2022, "en_cobro", 900000, "Cobro coactivo"]]);
  });
});
