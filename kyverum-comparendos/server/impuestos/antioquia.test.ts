import { afterEach, describe, expect, it, vi } from "vitest";

vi.mock("./capsolver", () => ({ resolverTurnstile: vi.fn(async () => "token"), capsolverConfigurado: () => true }));
const { consultarAntioquia, fechaAntioquia, leerEstadoCuenta, responder } = await import("./antioquia");

// Estructura real del cuestionario (13/11/2026); los nombres de personas son ficticios.
const CUESTIONARIO = {
  estadoService: { codigoEstado: 1 }, referencia: 5793170, referenciaSap: 0,
  preguntaModelo: { opcionesPregunta: ["2022", "2020", "2023", "2018"] },
  preguntaOrganismoTransito: { opcionesPregunta: ["YALI", "EL CARMEN DE VIBORAL", "SABANETA", "SAN PEDRO"] },
  preguntaNombrePropietario: { opcionesPregunta: ["PERSONA FICTICIA UNO", "BANCOLOMBIA S.A.", "PERSONA FICTICIA DOS"] },
};
const DATOS = { modelo: 2023, organismo: "STRIA TTOyTTE MCPAL SABANETA", propietario: "BANCOLOMBIA S.A." };
// Pagos con la forma real del portal (LLU730).
const ESTADO = {
  estadoCuenta: { avaluoComercial: 43_909_000, vigencia: 2026 },
  listaDetallePagos: [
    { vigencia: 2022, tipoLiquidacion: "I", formularioLiquidacion: "311685772", avaluoComercial: 44_411_811, impuesto: 389_000, totalPagar: 408_000, fechaPago: 1656392400000 },
    { vigencia: 2023, tipoLiquidacion: "I", formularioLiquidacion: "312203756", avaluoComercial: 44_411_811, impuesto: 666_000, descuento: 66_600, totalPagar: 620_850, fechaPago: 1677646800000 },
  ],
  listaVigenciasAdeudas: [], listaProcesoFiscal: [], listaBloqueo: [],
};

afterEach(() => { vi.unstubAllGlobals(); });

describe("impuesto de Antioquia", () => {
  it("responde el cuestionario con los datos de la flota", () => {
    expect(responder(CUESTIONARIO, DATOS)).toEqual({ respuestaModelo: "2023", respuestaOrganismoTransito: "SABANETA", respuestaNombrePropietario: "BANCOLOMBIA S.A." });
    expect(responder(CUESTIONARIO, { ...DATOS, organismo: "STRIA TTOyTTE EL CARMEN DE VIBORAL" }).respuestaOrganismoTransito).toBe("EL CARMEN DE VIBORAL");
    // Sin coincidencia no adivina.
    expect(responder(CUESTIONARIO, { modelo: 2025, organismo: "STRIA DE TTOyTTE MEDELLIN", propietario: "RENTING COLOMBIA S.A.S." })).toEqual({ respuestaModelo: null, respuestaOrganismoTransito: null, respuestaNombrePropietario: null });
  });

  it("lee pagos, deudas y cobro del estado de cuenta", () => {
    expect(fechaAntioquia(1656392400000)).toBe("2022-06-28");
    expect(leerEstadoCuenta(ESTADO)).toEqual([
      { vigencia: 2023, valor: 0, estado: "al_dia", vence: null, fechaPago: "2023-03-01", valorPagado: 620_850, avaluo: 44_411_811, formulario: "312203756", proceso: null },
      { vigencia: 2022, valor: 0, estado: "al_dia", vence: null, fechaPago: "2022-06-28", valorPagado: 408_000, avaluo: 44_411_811, formulario: "311685772", proceso: null },
    ]);
    const conDeuda = leerEstadoCuenta({ ...ESTADO, listaVigenciasAdeudas: [{ vigencia: 2026 }, { vigencia: "2025", totalPagar: 1_250_000 }], listaProcesoFiscal: [{ vigencia: "2025", descripcionProcesoFiscal: "Cobro coactivo" }] });
    expect(conDeuda.slice(0, 2)).toEqual([
      { vigencia: 2026, valor: null, estado: "en_mora", vence: null, proceso: null, fechaPago: null, valorPagado: null, formulario: null, avaluo: 43_909_000 },
      { vigencia: 2025, valor: 1_250_000, estado: "en_cobro", vence: null, proceso: "Cobro coactivo", fechaPago: null, valorPagado: null, formulario: null, avaluo: null },
    ]);
  });

  it("consulta con el NIT con dígito de verificación y, si no aparece, sin él", async () => {
    const pedidos: { ruta: string; body: Record<string, unknown> }[] = [];
    const responder = (data: unknown, status = 200) => new Response(JSON.stringify(data), { status, headers: { "content-type": "application/json" } });
    let encontradoCon = "8909039388";
    vi.stubGlobal("fetch", vi.fn(async (url: string, init: RequestInit) => {
      const ruta = url.split("/").pop()!, body = JSON.parse(String(init.body));
      pedidos.push({ ruta, body });
      if (ruta === "obtenerCuestionarioEstadoCuenta") return body.identificacion === encontradoCon ? responder(CUESTIONARIO) : responder({ estadoService: { codigoEstado: 8 }, referencia: 0 });
      if (ruta === "validarCuestionarioEstadoCuenta") return responder({ codigo: 1, descripcion: "Exitoso" });
      return responder(ESTADO);
    }));
    const { PDFDocument } = await import("pdf-lib");
    const resAnt = await consultarAntioquia("LLU730", "890903938", DATOS);
    expect(resAnt.vigencias).toHaveLength(2);
    expect(resAnt.certificadoPdf?.subarray(0, 5).toString()).toBe("%PDF-");
    expect((await PDFDocument.load(resAnt.certificadoPdf!)).getPageCount()).toBe(1);
    expect(pedidos.map(p => [p.ruta, p.body.identificacion ?? p.body.numeroDocumento ?? (p.body.informacionDeclarante as { idsolicitante: string }).idsolicitante])).toEqual([
      ["obtenerCuestionarioEstadoCuenta", "8909039388"], ["validarCuestionarioEstadoCuenta", "8909039388"], ["consultarEstadoCuentaVehiculoHomePublico", "8909039388"],
    ]);

    pedidos.length = 0; encontradoCon = "890903938";
    const resAnt2 = await consultarAntioquia("LLU730", "890903938", DATOS);
    expect(resAnt2.vigencias).toHaveLength(2);
    expect(resAnt2.certificadoPdf?.subarray(0, 5).toString()).toBe("%PDF-");
    expect(pedidos.filter(p => p.ruta === "obtenerCuestionarioEstadoCuenta").map(p => p.body.identificacion)).toEqual(["8909039388", "890903938"]);

    // Ninguna de las dos formas lo encuentra: el portal no tiene el vehículo con ese NIT.
    encontradoCon = "otro";
    expect(await consultarAntioquia("LLU730", "890903938", DATOS)).toEqual({ vigencias: [] });
    // Un cuestionario sin opción que coincida no se responde a ciegas.
    encontradoCon = "8909039388";
    await expect(consultarAntioquia("LLU730", "890903938", { ...DATOS, modelo: 2030 })).rejects.toThrow(/sin respuesta para Modelo/);
  });
});
