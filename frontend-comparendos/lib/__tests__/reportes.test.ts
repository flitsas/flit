import { describe, expect, it } from "vitest";
import { accionesProductividad, errorRango, etiquetaMes, formatoTasa, FRENTES, hrefBandeja, pesosCorto, textoPeriodo, inicioDeMes, numeroCorto, topeEje, totalesProductividad, valorSerie, type PuntoMensual } from "@/lib/reportes";

const punto: PuntoMensual = { periodo: "2026-10", ingresados: 4, valorIngresado: 100, dpEnviados: 2, dpFavorables: 1, ahorro: 50, pagosCc: 1, pagosPc: 2, pagosBc: 3 };

describe("reportes", () => {
  it("formatea la tasa con coma y sin respuestas muestra raya", () => {
    expect(formatoTasa(0.5)).toBe("50 %");
    expect(formatoTasa(2 / 3)).toBe("66,7 %");
    expect(formatoTasa(null)).toBe("—");
  });

  it("suma los pagos por tipo y trata un mes vacío como cero", () => {
    expect(valorSerie(punto, "pagos")).toBe(6);
    expect(valorSerie(punto, "ahorro")).toBe(50);
    expect(valorSerie(null, "ingresados")).toBe(0);
  });

  it("redondea el tope del eje y acorta números", () => {
    expect(topeEje(0)).toBe(1);
    expect(topeEje(7)).toBe(10);
    expect(topeEje(1600000)).toBe(2000000);
    expect(topeEje(230)).toBe(250);
    expect(numeroCorto(1604100)).toBe("1,6 M");
    expect(numeroCorto(12000)).toBe("12 mil");
    expect(numeroCorto(7)).toBe("7");
    // Se sube de escala cuando el redondeo llega a 1.000 (REX): nunca «1000 M» ni «1000 mil».
    expect(numeroCorto(999_950_000)).toBe("1 mil M");
    expect(numeroCorto(960_000_000)).toBe("960 M");
    expect(numeroCorto(999_960)).toBe("1 M");
    expect(numeroCorto(999.96)).toBe("1 mil");
    expect(numeroCorto(-999_950_000)).toBe("-1 mil M");
  });

  it("etiqueta meses y calcula el inicio de mes", () => {
    expect(etiquetaMes("2026-10")).toBe("oct 26");
    expect(etiquetaMes("2026-01", false)).toBe("ene");
    expect(inicioDeMes("2026-10-09")).toBe("2026-10-01");
  });

  it("valida el rango como la API", () => {
    expect(errorRango("2026-10-01", "2026-10-09")).toBeNull();
    expect(errorRango("2026-10-10", "2026-10-09")).toMatch(/posterior/);
    expect(errorRango("2020-01-01", "2026-10-09")).toMatch(/tres años/);
    expect(errorRango("", "2026-10-09")).toMatch(/dos fechas/);
  });

  it("totaliza la productividad por métrica", () => {
    const base = { usuarioId: "u", usuario: "A", gestionados: 4, dpEnviados: 2, contraventoresAsignados: 1, pagos: 1, avisosManuales: 0, ocrRegistrados: 0, respuestasOt: 2 };
    const t = totalesProductividad([base, { ...base, usuarioId: "v", gestionados: 1 }]);
    expect(t.gestionados).toBe(5);
    expect(t.respuestasOt).toBe(4);
  });
});

describe("accionesProductividad", () => {
  it("dice lo que hizo el usuario, en el orden de las columnas", () => {
    expect(accionesProductividad(["avisosManuales", "contraventoresAsignados"])).toBe("Asignó contraventor · Envió aviso");
    expect(accionesProductividad([])).toBe("—");
  });
});

describe("lente de dinero (rediseño S2)", () => {
  it("abrevia las cifras grandes en pesos y deja enteras las chicas", () => {
    expect(pesosCorto(3_900_000_000)).toBe("$ 3,9 mil M");
    expect(pesosCorto(126_200_000)).toBe("$ 126,2 M");
    expect(pesosCorto(604_100)).toBe("$ 604.100");
    expect(pesosCorto(null)).toBe("—");
  });

  it("cada frente lleva a la bandeja con las claves de aQuery, la empresa y el NIT", () => {
    const porClave = Object.fromEntries(FRENTES.map((f) => [f.clave, hrefBandeja(f.query)]));
    expect(porClave).toEqual({
      proximosAVencer: "/bandeja?rapido=ProximosAVencer",
      caducidadInmediata: "/bandeja?juridico=CaducidadInmediata",
      sinContraventor: "/bandeja?rapido=SinContraventor",
      cobroCoactivo: "/bandeja?cobroCoactivo=true",
      rechazadosOt: "/bandeja?rapido=RechazadosOt",
      sinGestion: "/bandeja?sinGestion=true",
      vencidos: "/bandeja?estadoLegal=Vencido",
    });
    expect(hrefBandeja({ rapido: "Radar" }, { empresa: "e1", nit: "n1" })).toBe("/bandeja?rapido=Radar&empresa=e1&nit=n1");
  });

  it("escribe el periodo visible de lo pagado", () => {
    expect(textoPeriodo("2026-11-01", "2026-11-19")).toBe("1 al 19 de noviembre de 2026");
    expect(textoPeriodo("2026-10-15", "2026-11-19")).toBe("15 de octubre de 2026 al 19 de noviembre de 2026");
  });
});

describe("Inicio del gerente (Epic #14971, HU #14978)", () => {
  // Uso de ejemplo: queryCalendario("2026-12", "2026-12-11", "caducidad") → lo que caduca del 11 al 31 de diciembre.
  it("el calendario abre la bandeja desde hoy en el mes en curso y con el mes completo en los demás", async () => {
    const { queryCalendario, finDeMes } = await import("@/lib/reportes");
    expect(queryCalendario("2026-12", "2026-12-11", "caducidad")).toEqual({ caducidadDesde: "2026-12-11", caducidadHasta: "2026-12-31", pagado: "false" });
    expect(queryCalendario("2027-02", "2026-12-11", "prescripcion")).toEqual({ prescripcionDesde: "2027-02-01", prescripcionHasta: "2027-02-28", pagado: "false" });
    expect(finDeMes("2028-02")).toBe("2028-02-29");
  });

  it("dice la hora de la última actualización en hora de Colombia, el día si no es de hoy y avisa si es vieja", async () => {
    const { textoActualizacion } = await import("@/lib/reportes");
    const ahora = new Date("2026-12-11T20:00:00Z"); // 3:00 p. m. en Colombia
    expect(textoActualizacion("2026-12-11T14:42:00Z", ahora)).toEqual({ texto: "Actualizado a las 9:42 a. m.", nota: null, viejo: false });
    expect(textoActualizacion("2026-12-09T14:42:00Z", ahora)).toEqual({ texto: "Actualizado el 9 de diciembre", nota: null, viejo: false });
    expect(textoActualizacion("2026-11-28T14:42:00Z", ahora)).toEqual({ texto: "Datos al 28 de noviembre", nota: "Hace 13 días que no se actualizan.", viejo: true });
    // A las 11 p. m. del 10 en Colombia ya es 11 en UTC: sigue siendo «el 10», no «hoy».
    expect(textoActualizacion("2026-12-11T04:00:00Z", ahora)?.texto).toBe("Actualizado el 10 de diciembre");
    expect(textoActualizacion(null, ahora)).toBeNull();
    expect(textoActualizacion("no es fecha", ahora)).toBeNull();
  });
});
