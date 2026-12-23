import { describe, expect, it } from "vitest";
import { accionesProductividad, errorRango, etiquetaMes, formatoTasa, FRENTES, hrefBandeja, pesosCorto, textoEnCartas, textoPeriodo, inicioDeMes, numeroCorto, topeEje, totalesProductividad, valorSerie, type PuntoMensual } from "@/lib/reportes";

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

  it("dice en cuántas cartas salieron solo si son menos que los enviados", () => {
    expect(textoEnCartas(40, 3)).toBe("en 3 cartas");
    expect(textoEnCartas(2, 1)).toBe("en 1 carta");
    for (const c of [2, 0, null, undefined]) expect(textoEnCartas(2, c)).toBeNull();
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
    expect(textoActualizacion("2026-11-28T14:42:00Z", ahora)).toEqual({ texto: "Datos al 28 de noviembre", nota: "hace 13 días que no se actualizan", viejo: true });
    // A las 11 p. m. del 10 en Colombia ya es 11 en UTC: sigue siendo «el 10», no «hoy».
    expect(textoActualizacion("2026-12-11T04:00:00Z", ahora)?.texto).toBe("Actualizado el 10 de diciembre");
    expect(textoActualizacion(null, ahora)).toBeNull();
    expect(textoActualizacion("no es fecha", ahora)).toBeNull();
  });
});

describe("utilidades del gerente (Epic #14971, HU #14979)", () => {
  // Uso de ejemplo: cifraHallazgo({ cifra: 24, unidad: "porcentaje", tipo: "tendencia" }) → «+24 %».
  it("la cifra de un hallazgo respeta la escala del contrato (0–100) y el signo solo en la tendencia", async () => {
    const { cifraHallazgo, porcentajeCorto } = await import("@/lib/gerente");
    expect(cifraHallazgo({ cifra: 137, unidad: "cantidad", tipo: "cobroCoactivo" })).toBe("137");
    expect(cifraHallazgo({ cifra: 5975, unidad: "cantidad", tipo: "evitables" })).toBe("5.975");
    expect(cifraHallazgo({ cifra: 23, unidad: "porcentaje", tipo: "autoridadPrincipal" })).toBe("23 %");
    expect(cifraHallazgo({ cifra: 24, unidad: "porcentaje", tipo: "tendencia" })).toBe("+24 %");
    expect(cifraHallazgo({ cifra: -12.5, unidad: "porcentaje", tipo: "tendencia" })).toBe("−12,5 %");
    // La cartera viene en 0–1.
    expect(porcentajeCorto(0.71)).toBe("71 %");
    expect(porcentajeCorto(0.023)).toBe("2,3 %");
    expect(porcentajeCorto(null)).toBe("—");
  });

  it("el enlace de una cifra suma empresa, NIT y origen sin pisar lo que trae", async () => {
    const { hrefEnlace } = await import("@/lib/gerente");
    expect(hrefEnlace({ destino: "bandeja", ruta: "/bandeja", query: { cobroCoactivo: "true" } }, { empresa: "e1", nit: "n1" })).toBe(
      "/bandeja?cobroCoactivo=true&nits=n1&empresa=e1&origen=reportes",
    );
    expect(hrefEnlace({ destino: "reportes", ruta: "/reportes/vehiculos", query: {} }, { empresa: "e1" })).toBe("/reportes/vehiculos?empresa=e1");
    expect(hrefEnlace({ destino: "reportes", ruta: "/reportes/gestion", query: {} })).toBe("/reportes/gestion");
  });

  it("revisión visual: la tendencia nunca dice «100 % menos» ni «igual» si no es exacto", async () => {
    const { lecturaTendencia, textoCambio } = await import("@/lib/gerente");
    expect(textoCambio(24.2)).toBe("24 %");
    expect(textoCambio(99.5)).toBe("99,5 %");
    expect(textoCambio(99.96)).toBe("99,9 %");
    expect(textoCambio(100)).toBe("100 %");
    expect(textoCambio(0.4)).toBe("0,4 %");
    expect(textoCambio(0.04)).toBe("menos de 0,1 %");
    const m = (periodo: string, cantidad: number) => ({ periodo, cantidad, valor: 0 });
    // El caso de la revisión: 3 contra un promedio de 600 es 99,5 % menos, no 100 %.
    expect(lecturaTendencia([m("2026-08", 600), m("2026-09", 600), m("2026-10", 600), m("2026-11", 3)], (p) => p, "2026-12-11")).toBe(
      "2026-11: 3 infracciones, 99,5 % menos que el promedio de los tres meses anteriores (600).",
    );
    expect(lecturaTendencia([m("2026-08", 10), m("2026-09", 10), m("2026-10", 10), m("2026-11", 0)], (p) => p, "2026-12-11")).toMatch(/100 % menos/);
  });

  it("el mes cerrado sale del corte min(hasta, hoy), igual que MesCerrado del backend", async () => {
    const { mesCerrado } = await import("@/lib/gerente");
    expect(mesCerrado("2026-12-11")).toBe("2026-11");
    expect(mesCerrado("2026-12-11", "2026-11-30")).toBe("2026-11");
    expect(mesCerrado("2026-12-11", "2026-11-15")).toBe("2026-10");
    // hasta después de hoy no cuenta: no se pasa de hoy.
    expect(mesCerrado("2026-12-11", "2026-12-31")).toBe("2026-11");
    expect(mesCerrado("2027-01-31")).toBe("2027-01");
    expect(mesCerrado("2027-01-01", "2026-12-31")).toBe("2026-12");
  });

  it("la lectura de la serie compara el último mes con el promedio de los tres anteriores", async () => {
    const { lecturaTendencia } = await import("@/lib/gerente");
    const m = (periodo: string, cantidad: number) => ({ periodo, cantidad, valor: 0 });
    const hoy = "2026-12-11";
    expect(lecturaTendencia([m("2026-08", 100), m("2026-09", 100), m("2026-10", 100), m("2026-11", 80)], (p) => p, hoy)).toBe(
      "2026-11: 80 infracciones, 20 % menos que el promedio de los tres meses anteriores (100).",
    );
    expect(lecturaTendencia([m("2026-08", 0), m("2026-09", 0), m("2026-10", 0), m("2026-11", 1)], (p) => p, hoy)).toBe("2026-11: 1 infracción; en los tres meses anteriores no hubo.");
    expect(lecturaTendencia([m("2026-11", 1)], (p) => p, hoy)).toBeNull();
    // REX: el mes de hoy no ha cerrado: se compara noviembre (cerrado) y no diciembre con 11 días.
    const serie = [m("2026-08", 600), m("2026-09", 655), m("2026-10", 710), m("2026-11", 812), m("2026-12", 50)];
    expect(lecturaTendencia(serie, (p) => p, "2026-12-11")).toBe("2026-11: 812 infracciones, 24 % más que el promedio de los tres meses anteriores (655).");
    // Si el último mes ya cerró (la serie termina antes de hoy), es el que se compara.
    expect(lecturaTendencia(serie, (p) => p, "2027-01-05")).toBe("2026-12: 50 infracciones, 93 % menos que el promedio de los tres meses anteriores (726).");
    // Con el mes en curso fuera, deben quedar cuatro meses cerrados.
    expect(lecturaTendencia(serie.slice(1), (p) => p, "2026-12-11")).toBeNull();
    // REX (2.ª vuelta): el corte es min(hasta, hoy), como MesCerrado del backend. Con hasta = 15-nov, noviembre no ha
    // cerrado: se compara octubre (710) con julio, agosto y septiembre.
    const conJulio = [m("2026-07", 590), ...serie.slice(0, 4)];
    expect(lecturaTendencia(conJulio, (p) => p, "2026-12-11", "2026-11-15")).toBe("2026-10: 710 infracciones, 15 % más que el promedio de los tres meses anteriores (615).");
    // Con hasta = 30-nov, noviembre ya cerró.
    expect(lecturaTendencia(conJulio, (p) => p, "2026-12-11", "2026-11-30")).toMatch(/^2026-11: 812 infracciones/);
  });
});
