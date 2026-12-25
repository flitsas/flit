import { describe, expect, it } from "vitest";
import { CONECTORES } from "./consultar";
import { tieneConector } from "./portales";
import { buscoVehiculo, filasDelDetalle, leerVigenciasPrisma } from "./prisma";

// Filas tal como llegan en `crearListECO` (PUS342 en Santander y PSZ013 en Caquetá, 19/11/2026).
const FILA = (anio: string, estado: string, valor: string) =>
  `<div class='clsTecla'><span>${anio}</span><span class='clsEstado'>${estado}</span><span>${valor}</span><i class='material-icons'>check</i><i class='material-icons'>chevron_right</i></div>`;

describe("impuesto en EDESK PRISMA (Santander y Caquetá)", () => {
  it("lee pagadas y con deuda, de la más reciente a la más antigua", () => {
    expect(leerVigenciasPrisma([FILA("2025", "Pagado", "$674.688"), FILA("2026", "Pagado", "$1.689.688")])).toEqual([
      { vigencia: 2026, valor: 0, estado: "al_dia", vence: null, fechaPago: null, valorPagado: 1_689_688, avaluo: null, formulario: null, proceso: null },
      { vigencia: 2025, valor: 0, estado: "al_dia", vence: null, fechaPago: null, valorPagado: 674_688, avaluo: null, formulario: null, proceso: null },
    ]);
    expect(leerVigenciasPrisma([FILA("2026", "Con deuda", "$5.772.000")])).toEqual([
      { vigencia: 2026, valor: 5_772_000, estado: "en_mora", vence: null, fechaPago: null, valorPagado: null, avaluo: null, formulario: null, proceso: null },
    ]);
    expect(leerVigenciasPrisma([FILA("2024", "Cobro coactivo", "$900.000")])[0]).toMatchObject({ estado: "en_cobro", valor: 900_000, proceso: "Cobro coactivo" });
    expect(leerVigenciasPrisma(["<div class='TxtVigencia col-lg-3'>2026</div><div class='TxtEstate col-lg-3 text-danger'>Proceso Jurídico</div><div class='TxtValuePaid col-lg-3'>$6.261.000</div>"])[0]).toMatchObject({ vigencia: 2026, estado: "en_cobro", valor: 6_261_000, proceso: "Cobro coactivo" });
  });

  it("no adivina: un estado o una fila que no reconoce es un error", () => {
    expect(() => leerVigenciasPrisma([FILA("2026", "En revisión", "$1.000")])).toThrow(/no reconocido/);
    expect(() => leerVigenciasPrisma(["Estado de cuenta"])).toThrow(/forma esperada/);
  });

  it("distingue vehículo encontrado, placa no inscrita y respuesta inesperada", () => {
    const aviso = { ErrorCode: "-1", ErrorMessage: "La placa ingresada no se encuentra inscrita en nuestra base de datos." };
    expect(buscoVehiculo({ ErrorCode: "0", JavaScriptActions: [{ FunctionName: "EdeskNavigationManagerPush", Parameter: { FunctionName: "IUVA.EviewDetailVehicles" } }] })).toBe(true);
    expect(buscoVehiculo(aviso)).toBeNull();
    expect(buscoVehiculo({ ErrorCode: "0", JavaScriptActions: [] })).toBe(false);
    expect(filasDelDetalle(aviso)).toEqual([]);
    expect(filasDelDetalle({ ErrorCode: "0", JavaScriptActions: [{ FunctionName: "crearListECO", Parameter: { items: [{ text: FILA("2026", "Pagado", "$1") }] } }] })).toHaveLength(1);
    expect(filasDelDetalle({ ErrorCode: "0", JavaScriptActions: [] })).toBeNull();
  });

  it("Santander, Caquetá, Huila, Putumayo, Arauca y La Guajira quedan con conector", () => {
    for (const dep of ["SANTANDER", "CAQUETA", "HUILA", "PUTUMAYO", "ARAUCA", "LA GUAJIRA"]) {
      expect(tieneConector(dep)).toBe(true);
      expect(CONECTORES[dep]).toBeTypeOf("function");
    }
  });
});
