import { describe, expect, it } from "vitest";
import { aQuery, contarFiltros, etiquetasAplicadas, FILTROS_VACIOS, filtrosAParams, filtrosDeParams, leerLista, quitarEtiqueta, VISTA_POR_DEFECTO, type FiltrosBandeja, type VistaBandeja } from "@/lib/filtros";

const f = (cambios: Partial<FiltrosBandeja>): FiltrosBandeja => ({ ...FILTROS_VACIOS, ...cambios });
const textos = (x: FiltrosBandeja, nombres: Record<string, string> = {}) => etiquetasAplicadas(x, nombres).map((e) => e.texto);

describe("menú «Filtros» y etiquetas (HU #13868)", () => {
  it("AC3: «no es» viaja solo para las listas que tienen valores", () => {
    expect(aQuery(f({ organismos: ["o1"], fuente: [], negar: ["organismos", "fuente"] })).negar).toBe("organismos");
    expect(aQuery(f({ negar: ["fuente"] })).negar).toBeUndefined();
    expect(aQuery(f({ placas: ["ABC123", "XYZ987"], numeros: ["A1"] }))).toMatchObject({ placas: "ABC123,XYZ987", numeros: "A1" });
  });

  it("AC3: lee una lista pegada desde Excel, sin repetidos y en mayúsculas", () => {
    expect(leerLista("abc123\r\nXYZ987\n\nabc123")).toEqual(["ABC123", "XYZ987"]);
    expect(leerLista("A1, B2;C3\tD4")).toEqual(["A1", "B2", "C3", "D4"]);
    expect(leerLista("   ")).toEqual([]);
  });

  it("AC4: «Activos» es la etiqueta por defecto y la bandeja vacía no muestra otras", () => {
    expect(etiquetasAplicadas(FILTROS_VACIOS)).toEqual([{ clave: "activos", texto: "Activos", porDefecto: true }]);
    expect(textos(f({ activos: "inactivos" }))).toEqual(["Solo inactivos"]);
    expect(textos(f({ activos: "todos" }))).toEqual([]);
  });

  it("AC4: cada filtro aplicado tiene su etiqueta legible, con «es / no es» y nombres", () => {
    expect(
      textos(
        f({
          rapido: "Radar",
          estadoLegal: ["Caducado"],
          organismos: ["o1"],
          negar: ["organismos"],
          placas: ["A", "B", "C"],
          imposicionDesde: "2026-01-01",
          pagado: "false",
          resultadoDp: "SinRespuesta",
        }),
        { o1: "Bogotá" },
      ),
    ).toEqual([
      "Radar de vencimientos (7 días hábiles)",
      "Plazo legal: Caducado",
      "Activos",
      "Organismo de tránsito no es Bogotá",
      "Placa es 3 valores",
      "Imposición: desde 01 de ene de 2026",
      "Resultado del DP: Enviado, sin respuesta",
      "Sin pago",
    ]);
    expect(textos(f({ estadoProceso: ["DerechoPeticion"], activos: "todos" }))).toEqual(["Estado del proceso es Derecho de petición"]);
  });

  it("AC4: la × quita solo ese filtro; quitar «Activos» deja ver activos e inactivos", () => {
    const x = f({ organismos: ["o1"], negar: ["organismos", "fuente"], fuente: ["Simit"], imposicionDesde: "2026-01-01", imposicionHasta: "2026-02-01" });
    expect(quitarEtiqueta(x, "organismos")).toMatchObject({ organismos: [], negar: ["fuente"], fuente: ["Simit"] });
    expect(quitarEtiqueta(x, "imposicion")).toMatchObject({ imposicionDesde: "", imposicionHasta: "" });
    expect(quitarEtiqueta(x, "activos").activos).toBe("todos");
    expect(quitarEtiqueta(f({ rapido: "Radar" }), "rapido").rapido).toBeNull();
  });
});

describe("filtros de la bandeja en la URL (rediseño S1)", () => {
  const ida = (x: FiltrosBandeja, vista?: Partial<VistaBandeja>) => filtrosDeParams(filtrosAParams(x, { ...VISTA_POR_DEFECTO, ...vista }));

  it("la bandeja de fábrica deja la URL limpia", () => {
    expect(filtrosAParams(FILTROS_VACIOS).toString()).toBe("");
    expect(filtrosDeParams(new URLSearchParams())).toEqual({ filtros: FILTROS_VACIOS, vista: VISTA_POR_DEFECTO });
  });

  it("ida y vuelta: listas, «no es», fechas, sí/no, atajos, orden, página y empresa", () => {
    const x = f({
      buscar: "abc",
      placas: ["ABC123", "XYZ987"],
      organismos: ["o1"],
      negar: ["organismos"],
      imposicionDesde: "2026-01-01",
      imposicionHasta: "2026-02-01",
      estadoLegal: ["Caducado"],
      pagado: "false",
      conDp: "true",
      resultadoDp: "Favorable",
      activos: "todos",
      sinGestion: true,
      rapido: "ProximosAVencer",
      juridico: "C038",
    });
    const vista = { orden: "valor", descendente: true, pagina: 3, tamano: 20, empresa: "e1" };
    expect(ida(x, vista)).toEqual({ filtros: x, vista });
  });

  it("acepta lo que mandan el dashboard y Reportes: ?nit= suelto y ?rapido=Radar", () => {
    const { filtros, vista } = filtrosDeParams(new URLSearchParams("rapido=Radar&nit=n1&empresa=e9"));
    expect(filtros).toEqual(f({ rapido: "Radar", nits: ["n1"] }));
    expect(vista.empresa).toBe("e9");
  });

  it("acepta tal cual los enlaces del Inicio (S2), con empresa y NIT opcionales", () => {
    const casos: [string, Partial<FiltrosBandeja>][] = [
      ["rapido=ProximosAVencer", { rapido: "ProximosAVencer" }],
      ["rapido=SinContraventor", { rapido: "SinContraventor" }],
      ["rapido=RechazadosOt", { rapido: "RechazadosOt" }],
      ["rapido=Radar", { rapido: "Radar" }],
      ["sinGestion=true", { sinGestion: true }],
      ["estadoLegal=Caducado", { estadoLegal: ["Caducado"] }],
      ["cobroCoactivo=true", { cobroCoactivo: "true" }],
      ["juridico=CaducidadInmediata", { juridico: "CaducidadInmediata" }],
    ];
    for (const [q, esperado] of casos) {
      expect(filtrosDeParams(new URLSearchParams(q)).filtros).toEqual(f(esperado));
      const { filtros, vista } = filtrosDeParams(new URLSearchParams(`${q}&empresa=e1&nit=n1`));
      expect(filtros).toEqual(f({ ...esperado, nits: ["n1"] }));
      expect(vista.empresa).toBe("e1");
    }
  });

  it("ignora lo que no reconoce sin romper la bandeja", () => {
    const { filtros, vista } = filtrosDeParams(
      new URLSearchParams("rapido=Otro&pagado=quizas&estadoLegal=Caducado,Inventado&imposicionDesde=ayer&negar=nada&orden=hack&descendente=true&pagina=-2&tamano=999&activos=raro"),
    );
    expect(filtros).toEqual(f({ estadoLegal: ["Caducado"] }));
    expect(vista).toEqual(VISTA_POR_DEFECTO);
  });
});

describe("filtros que llegan desde Reportes y el Inicio (Epic #14971, HU #14977)", () => {
  const todos: Partial<FiltrosBandeja> = {
    fotomulta: "true",
    codigoInfraccion: ["D02", "C35"],
    caducidadDesde: "2027-01-01",
    caducidadHasta: "2027-01-31",
    prescripcionDesde: "2027-02-01",
    prescripcionHasta: "2027-02-28",
    tipologia: "DCI",
    mismoConductorQue: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11",
    sinDpFavorable: true,
  };

  it("AC1: los 7 filtros nuevos viajan a la API con las claves del contrato", () => {
    expect(aQuery(f(todos))).toMatchObject({
      fotomulta: "true",
      codigoInfraccion: "D02,C35",
      caducidadDesde: "2027-01-01",
      caducidadHasta: "2027-01-31",
      prescripcionDesde: "2027-02-01",
      prescripcionHasta: "2027-02-28",
      tipologia: "DCI",
      mismoConductorQue: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11",
      sinDpFavorable: true,
    });
    // Sin valor no viajan: la bandeja de fábrica pide lo mismo que antes.
    const vacia = aQuery(FILTROS_VACIOS);
    for (const k of ["fotomulta", "codigoInfraccion", "caducidadDesde", "tipologia", "mismoConductorQue", "sinDpFavorable"]) expect(vacia[k]).toBeUndefined();
  });

  it("AC1: ida y vuelta por la URL, con el origen del enlace", () => {
    const x = f(todos);
    const p = filtrosAParams(x, { ...VISTA_POR_DEFECTO, origen: "reportes" });
    expect(p.get("origen")).toBe("reportes");
    expect(filtrosDeParams(p)).toEqual({ filtros: x, vista: { ...VISTA_POR_DEFECTO, origen: "reportes" } });
    // El origen no es un filtro: no va a la API.
    expect(aQuery(x)).not.toHaveProperty("origen");
  });

  it("AC1: acepta el enlace de «Lo que se pudo evitar» del Inicio tal como lo arma Reportes", () => {
    const { filtros, vista } = filtrosDeParams(new URLSearchParams("codigoInfraccion=d02,C35&pagado=false&origen=inicio"));
    expect(filtros).toEqual(f({ codigoInfraccion: ["D02", "C35"], pagado: "false" }));
    expect(vista.origen).toBe("inicio");
  });

  it("AC2: cada filtro nuevo tiene una etiqueta corta, y la × quita solo ese", () => {
    const x = f(todos);
    expect(textos(x)).toEqual(
      expect.arrayContaining([
        "Detectados por cámara",
        "Infracción D02, C35",
        "Caduca en enero de 2027",
        "Prescribe en febrero de 2027",
        "Tipología DCI",
        "Mismo conductor",
        "Sin DP favorable",
      ]),
    );
    // Nada pasa de 36 caracteres: la etiqueta no parte línea y debe caber a 360 px.
    for (const t of textos(x)) expect(t.length).toBeLessThanOrEqual(36);
    expect(textos(f({ codigoInfraccion: ["A01", "B02", "C03", "D04"] }))).toContain("Infracción 4 códigos");
    // Un rango que no es un mes completo dice sus dos fechas, como las demás fechas de la tira.
    expect(textos(f({ caducidadDesde: "2027-01-05" }))).toContain("Caduca: desde 05 de ene de 2027");
    expect(quitarEtiqueta(x, "caducidad")).toEqual({ ...x, caducidadDesde: "", caducidadHasta: "" });
    expect(quitarEtiqueta(x, "codigoInfraccion")).toEqual({ ...x, codigoInfraccion: [] });
    expect(quitarEtiqueta(x, "sinDpFavorable")).toEqual({ ...x, sinDpFavorable: false });
    expect(quitarEtiqueta(x, "mismoConductorQue")).toEqual({ ...x, mismoConductorQue: "" });
  });

  it("AC3: los valores mal escritos se ignoran sin romper el resto", () => {
    const { filtros, vista } = filtrosDeParams(
      new URLSearchParams("fotomulta=si&codigoInfraccion=C29,<script>&caducidadDesde=enero&tipologia=D C I&mismoConductorQue=123&sinDpFavorable=1&origen=otro&pagado=false"),
    );
    expect(filtros).toEqual(f({ codigoInfraccion: ["C29"], pagado: "false" }));
    expect(vista).toEqual(VISTA_POR_DEFECTO);
  });

  it("AC4: el conductor viaja solo como id de un comparendo y la etiqueta no muestra documento", () => {
    const x = f({ mismoConductorQue: "3f2c1a9e-0b7d-4c55-9e21-7a0d5b6c8e11" });
    const p = filtrosAParams(x);
    expect([...p.keys()]).toEqual(["mismoConductorQue"]);
    expect(etiquetasAplicadas(x)).toEqual([expect.objectContaining({ clave: "activos" }), { clave: "mismoConductorQue", texto: "Mismo conductor" }]);
  });

  it("Frente 7: ventana de descuento y etapa en SIMIT viajan a la API y a la URL, y se leen de vuelta", () => {
    const x = f({ ventanaDescuento: ["Descuento50"], etapaSimit: ["Multa", "CobroCoactivo"] });
    expect(aQuery(x)).toMatchObject({ ventanaDescuento: "Descuento50", etapaSimit: "Multa,CobroCoactivo" });
    expect(aQuery(FILTROS_VACIOS).ventanaDescuento).toBeUndefined();
    expect(filtrosDeParams(filtrosAParams(x)).filtros).toEqual(x);
    expect(textos(x)).toEqual(expect.arrayContaining(["Ventana de descuento: Descuento 50%", "Etapa en SIMIT: Multa, Cobro coactivo"]));
    expect(quitarEtiqueta(x, "ventanaDescuento")).toEqual({ ...x, ventanaDescuento: [] });
    expect(quitarEtiqueta(x, "etapaSimit")).toEqual({ ...x, etapaSimit: [] });
  });

  it("Frente 7: lo que no es de los catálogos se ignora (enlace viejo o editado a mano)", () => {
    const { filtros } = filtrosDeParams(new URLSearchParams("ventanaDescuento=Descuento50,Otra&etapaSimit=Multa,Inventada"));
    expect(filtros.ventanaDescuento).toEqual(["Descuento50"]);
    expect(filtros.etapaSimit).toEqual(["Multa"]);
  });

  it("Frente 7: la etapa en SIMIT cuenta como un filtro del menú; la ventana no (la eligen las tarjetas)", () => {
    expect(contarFiltros(f({ etapaSimit: ["Multa"] }))).toBe(1);
    expect(contarFiltros(f({ ventanaDescuento: ["Descuento25"] }))).toBe(0);
  });

  it("Frente 7: un enlace viejo con Vencido o En tiempo se ignora; Caducado, Prescrito y Sin notificación valen", () => {
    expect(filtrosDeParams(new URLSearchParams("estadoLegal=Vencido")).filtros.estadoLegal).toEqual([]);
    expect(filtrosDeParams(new URLSearchParams("estadoLegal=EnTiempo")).filtros.estadoLegal).toEqual([]);
    expect(filtrosDeParams(new URLSearchParams("estadoLegal=Vencido,Caducado,EnTiempo,Prescrito")).filtros.estadoLegal).toEqual(["Caducado", "Prescrito"]);
    // El reporte del gerente enlaza con SinNotificar: sin filtro abriría toda la bandeja.
    expect(filtrosDeParams(new URLSearchParams("estadoLegal=SinNotificar&pagado=false")).filtros.estadoLegal).toEqual(["SinNotificar"]);
  });

  it("Frente 7: la etiqueta dice «Plazo legal» para Caducado/Prescrito y «Estado legal» para Sin notificación; nunca «Plazo legal: Vencido»", () => {
    expect(textos(f({ estadoLegal: ["Caducado"] }))).toContain("Plazo legal: Caducado");
    expect(textos(f({ estadoLegal: ["Caducado", "Prescrito"] }))).toContain("Plazo legal: Caducado, Prescrito");
    expect(textos(f({ estadoLegal: ["SinNotificar"] }))).toContain("Estado legal: Sin notificación");
    expect(textos(filtrosDeParams(new URLSearchParams("estadoLegal=Vencido")).filtros).join("|")).not.toMatch(/Vencido/);
  });
});
