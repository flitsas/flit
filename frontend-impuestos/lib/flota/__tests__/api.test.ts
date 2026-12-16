import { readFileSync } from "node:fs";
import path from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  MOTIVOS_FILA_PAGO,
  NOMBRES_KPI,
  RUTAS_FLOTA,
  adaptarAlerta,
  adaptarAuditoria,
  adaptarCobertura,
  adaptarComposicion,
  adaptarDescuentos,
  adaptarEjecucion,
  adaptarKpis,
  adaptarPlaca,
  adaptarProyeccion,
  adaptarReproceso,
  listarEjecucionesHasta,
  obtenerAuditoria,
  obtenerProyeccion,
  queryPlacas,
  resumenPlacas,
  urlExportarAuditoria,
} from "@/lib/flota/api";
import { formatoMillones, formatoPorcentaje } from "@/lib/flota/formatoGerencial";

// Uso de ejemplo: adaptarPlaca(filaDelContrato) → PlacaFlota interna. Contrato: contracts/openapi/impuestos.v1.yaml 1.4.0
// (PlacaFlota, Ejecucion, CoberturaContactos, KpisGerenciales, DescuentosGerenciales, ComposicionFlota,
// ObligacionAuditoria, PaginaAlertas). Datos con placeholders.

describe("adaptadores del contrato 1.4.0", () => {
  it("PlacaFlota: origenes EXPRESS+LOTE → «AMBOS»; resultado → resultadoStatus; senalesActivas booleano", () => {
    const p = adaptarPlaca({ placa: "ABC123", origenes: ["LOTE", "EXPRESS"], resultado: "con_deuda", senalesActivas: true, departamento: { codigo: "05", nombre: "Antioquia" }, ejecuciones: 2, total: null, ejecucionId: "E7" });
    expect(p).toMatchObject({ origen: "AMBOS", resultadoStatus: "con_deuda", senalesActivas: 1, total: null, departamento: { codigo: "05", nombre: "Antioquia" }, ejecucionId: "E7" });
    expect(adaptarPlaca({ placa: "XYZ789", origenes: ["EXPRESS"] }).ejecucionId).toBeNull();
    expect(adaptarPlaca({ placa: "XYZ789", origenes: ["EXPRESS"] }).origen).toBe("EXPRESS");
  });

  it("Ejecucion: id = ejecucionId estable; sin ejecucionId (ítems anteriores a 1.4.0) cae a itemId:numero", () => {
    const base = { numero: 2, itemId: "I1", liquidacion: { id: "L1", tipo: "INDIVIDUAL" }, disparo: "CARGA", iniciadoEn: "2026-12-10T15:00:00Z", estado: "EXITOSO", vigencias: [], recibos: [] };
    expect(adaptarEjecucion({ ...base, ejecucionId: "E7" }).id).toBe("E7");
    expect(adaptarEjecucion({ ...base, ejecucionId: null }).id).toBe("I1:2");
  });

  it("Ejecucion: contacto, cambio de propietario y vigencias con fechaLimite y total (null ≠ 0)", () => {
    const e = adaptarEjecucion({
      numero: 2,
      itemId: "I1",
      liquidacion: { id: "L1", tipo: "MASIVA", nombreArchivo: "flota.xlsx" },
      disparo: "LIQUIDAR_AHORA",
      iniciadoEn: "2026-12-10T15:00:00Z",
      estado: "EXITOSO",
      resultado: "sin_obligacion",
      resultadoMotivo: "excluido",
      parcial: false,
      vigencias: [{ periodo: 2026, total: 884000, descuentos: null, fechaLimite: "2026-12-20", otrosCargos: [{ concepto: "Semaforización", valor: 1000 }], senales: [{ tipo: "RECIBO_POR_VENCER", dias: 10, texto: "Recibo por vencer" }] }],
      recibos: [{ id: "R1", tipo: "RECIBO", periodos: [2026], estado: "GUARDADO", descarga: "/x" }],
      contacto: { origenDireccion: "CONFIGURACION", origenCorreo: "RUNT", origenTelefono: "NINGUNO", nombre: "Sede Antioquia" },
      senales: { cambioPropietario: true },
      tieneRunt: true,
    });
    expect(e).toMatchObject({ statusMotivo: "excluido", resultadoStatus: "sin_obligacion", origenDireccion: "CONFIGURACION", contactoNombre: "Sede Antioquia", cambioPropietario: true });
    expect(e.vigencias[0]).toMatchObject({ periodo: "2026", totalAPagar: 884000, descuentos: null, vencimiento: "2026-12-20", otrosCargos: [{ descripcion: "Semaforización", monto: 1000 }] });
    expect(e.vigencias[0].senales?.[0]).toMatchObject({ tipo: "RECIBO_POR_VENCER", dias: 10 });
    expect(e.recibos[0]).toMatchObject({ tipo: "VIGENCIA", periodos: ["2026"] });
  });

  it("ResultadoReproceso: aceptadas y rechazadas con la etiqueta del contrato por motivo", () => {
    const r = adaptarReproceso({
      aceptadas: 2,
      rechazadas: [
        { placa: "AAA111", motivo: "EN_CURSO" },
        { placa: "BBB222", motivo: "PLACA_NO_ENCONTRADA" },
        { placa: "C", motivo: "PLACA_INVALIDA" },
      ],
    });
    expect(r).toEqual({
      aceptadas: 2,
      rechazadas: [
        { placa: "AAA111", motivo: "La placa tiene una liquidación en curso." },
        { placa: "BBB222", motivo: "La placa no es de tu compañía." },
        { placa: "C", motivo: "La placa no es válida." },
      ],
    });
  });

  it("CoberturaContactos: solo un contacto PROPIO ocupa el departamento", () => {
    const c = adaptarCobertura({
      habilitados: 32,
      conContacto: 7,
      usanGeneral: 25,
      sinConfiguracion: 0,
      departamentos: [
        { departamento: { codigo: "05", nombre: "Antioquia" }, contacto: { id: "c1", nombre: "Sede Norte" }, fuente: "PROPIO" },
        { departamento: { codigo: "11", nombre: "Bogotá D.C." }, contacto: { id: "c0", nombre: "General" }, fuente: "GENERAL" },
      ],
    });
    expect(c.totalDepartamentos).toBe(32);
    expect(c.departamentos).toEqual([
      { codigo: "05", nombre: "Antioquia", contactoId: "c1", contactoNombre: "Sede Norte" },
      { codigo: "11", nombre: "Bogotá D.C.", contactoId: null, contactoNombre: null },
    ]);
  });

  it("KpisGerenciales: sin presupuesto → null; mezcla de fuentes; nombre por código", () => {
    const k = adaptarKpis(
      {
        anio: 2026,
        sinPresupuesto: true,
        cascada: { presupuesto: null, liquidado: 80, descuentoInformado: 5, pagado: 60, pendiente: 20 },
        kpis: [{ codigo: "DESCUENTO_INFORMADO", valor: 5, unidad: "PESOS", mezcla: { porcentajeInformadoORegistrado: 70, porcentajeInferido: 30, vigenciasSinDato: 2 } }],
      },
      2026,
    );
    expect(k.presupuesto).toBeNull();
    expect(k.kpis[0]).toMatchObject({ nombre: "Descuento informado por el portal", porcentajeInformado: 70, porcentajeInferido: 30, vigenciasSinDato: 2, unidad: "PESOS" });
  });

  it("DescuentosGerenciales: recibos por placa agrupados por departamento y fecha límite", () => {
    const d = adaptarDescuentos({
      porDepartamento: [{ departamento: { codigo: "11", nombre: "Bogotá D.C." }, descuentoInformado: null, sinDatoDescuento: true, sinFechaLimite: false }],
      recibosPorVencer: [
        { placa: "AAA111", departamento: { codigo: "05", nombre: "Antioquia" }, fechaLimite: "2026-12-16", total: 1000 },
        { placa: "BBB222", departamento: { codigo: "05", nombre: "Antioquia" }, fechaLimite: "2026-12-16", total: null },
      ],
    });
    expect(d.porDepartamento[0]).toMatchObject({ nombre: "Bogotá D.C.", descuentoInformado: null, sinDatoDescuento: true });
    expect(d.recibosPorVencer).toEqual([{ departamento: "Antioquia", placas: 2, fechaLimite: "2026-12-16", dias: null, totalADesembolsar: 1000, descuentoInformado: null }]);
  });

  it("ComposicionFlota: atributosDisponibles false → energía y antigüedad no disponibles", () => {
    const c = adaptarComposicion({ atributosDisponibles: false, porDepartamento: [], porServicio: [], porEnergia: [{ etiqueta: "Eléctrico", placas: 1, total: 1 }], porAntiguedad: [] });
    expect(c.porEnergia).toBeNull();
    expect(c.porAntiguedad).toBeNull();
  });

  it("ObligacionAuditoria: apertura y cierre como las dos ejecuciones que determinaron el cierre", () => {
    const f = adaptarAuditoria({ id: "o1", placa: "ABC123", vigencia: 2025, estado: "PAGADA", fuentePago: "INFERIDO", reglaCierre: "PAZ_Y_SALVO", aperturaEn: "2026-03-01T15:00:00Z", cierreEn: "2026-04-20T15:00:00Z", aperturaItemId: "I8", cierreItemId: "I9", totalUltimo: 884000 });
    expect(f).toMatchObject({ obligacionId: "o1", ejecucionCierreId: "I9", total: 884000, ejecucionesCierre: [{ id: "I8" }, { id: "I9" }] });
  });

  it("PaginaAlertas: texto, monto y placas; accionable si trae placas", () => {
    const a = adaptarAlerta({ tipo: "RECIBO_POR_VENCER", codigo: "05", texto: "12 placas con recibo por vencer · $14,2 M", conteo: 12, monto: 14200000, placas: ["AAA111"] }, 0);
    expect(a).toMatchObject({ titulo: "12 placas con recibo por vencer · $14,2 M", total: 14200000, accionable: true, placas: ["AAA111"] });
  });

  it("la racha usa la frase clara como detalle y sigue siendo accionable", () => {
    const a = adaptarAlerta(
      { tipo: "RACHA_FALLAS", codigo: "05", texto: "Antioquia sumó cinco fallas seguidas", frase: "El portal del departamento falló al responder. Puedes relanzar la placa.", conteo: 1, placas: ["ABC123"], departamento: { codigo: "05", nombre: "Antioquia" } },
      0,
    );
    expect(a).toMatchObject({
      titulo: "Antioquia sumó cinco fallas seguidas",
      detalle: "El portal del departamento falló al responder. Puedes relanzar la placa.",
      accionable: true,
      placas: ["ABC123"],
    });
  });
});

// Contrato 1.4.0: GET …/placas/{placa}/ejecuciones admite pageSize hasta 100. «Ver más» acumula de a 20; pasadas las 100
// ejecuciones se piden varias páginas de 100 y se unen, en vez de un pageSize que el servidor rechaza con 400.
describe("listarEjecucionesHasta — pageSize ≤ 100", () => {
  afterEach(() => vi.unstubAllGlobals());
  const ejec = (n: number) => ({ ejecucionId: `E${n}`, numero: 1, itemId: `I${n}`, liquidacion: { id: "L1", tipo: "INDIVIDUAL" }, disparo: "CARGA", iniciadoEn: "2026-12-10T15:00:00Z", estado: "EXITOSO", vigencias: [], recibos: [] });

  it("hasta 100: una sola página con pageSize = cantidad", async () => {
    const fetchMock = vi.fn(async () => Response.json({ placa: "ABC123", resumen: { departamento: null }, items: [ejec(1)], total: 1, page: 1, pageSize: 40 }));
    vi.stubGlobal("fetch", fetchMock);
    const r = await listarEjecucionesHasta("ABC123", 40);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const url = new URL(String((fetchMock.mock.calls[0] as unknown[])[0]), "http://app");
    expect([url.searchParams.get("page"), url.searchParams.get("pageSize")]).toEqual(["1", "40"]);
    expect(r.items.map((e) => e.id)).toEqual(["E1"]);
  });

  it("120: páginas 1 y 2 de 100, unidas en orden", async () => {
    const fetchMock = vi.fn(async (u: RequestInfo | URL) => {
      const page = Number(new URL(String(u), "http://app").searchParams.get("page"));
      return Response.json({ placa: "ABC123", resumen: { departamento: null }, items: page === 1 ? [ejec(1), ejec(2)] : [ejec(3)], total: 130, page, pageSize: 100 });
    });
    vi.stubGlobal("fetch", fetchMock);
    const r = await listarEjecucionesHasta("ABC123", 120);
    const pedidos = fetchMock.mock.calls.map(([u]) => new URL(String(u), "http://app").searchParams);
    expect(pedidos.map((p) => [p.get("page"), p.get("pageSize")])).toEqual([
      ["1", "100"],
      ["2", "100"],
    ]);
    expect(r.items.map((e) => e.id)).toEqual(["E1", "E2", "E3"]);
    expect(r.total).toBe(130);
  });
});

/** x-flit-etiquetas del primer bloque tras `ancla` en el YAML del contrato (sin parser). */
function etiquetasTras(ancla: string): Record<string, string> {
  const yaml = readFileSync(path.resolve(__dirname, "../../../../contracts/openapi/impuestos.v1.yaml"), "utf8").replace(/\r\n/g, "\n");
  const decl = yaml.indexOf(ancla);
  expect(decl, ancla).toBeGreaterThanOrEqual(0);
  const marca = yaml.indexOf("x-flit-etiquetas:\n", decl);
  const sangria = marca - yaml.lastIndexOf("\n", marca) - 1;
  const etiquetas: Record<string, string> = {};
  for (const linea of yaml.slice(marca).split("\n").slice(1)) {
    const m = /^( *)([A-Z_]+): (.*)$/.exec(linea);
    if (!m || m[1].length <= sangria) break;
    etiquetas[m[2]] = m[3].replace(/^"(.*)"$/, "$1");
  }
  return etiquetas;
}

describe("etiquetas de flota iguales a x-flit-etiquetas del contrato 1.4.0", () => {
  it("KpiGerencial.codigo → NOMBRES_KPI", () => {
    expect(NOMBRES_KPI).toEqual(etiquetasTras("\n    KpiGerencial:\n"));
  });

  it("motivo de fila rechazada de la importación de pagos → MOTIVOS_FILA_PAGO", () => {
    const e = etiquetasTras("enum: [PLACA_INEXISTENTE, VIGENCIA_SIN_OBLIGACION");
    expect(e.PLACA_INEXISTENTE).toBe("La placa no es de tu compañía.");
    expect(MOTIVOS_FILA_PAGO).toEqual(e);
  });
});

// Contrato 1.5.0 (HU #14960, reporte gerencial con la estructura del diseño): fechaCorte y totalPlacas en todas las
// respuestas; cascada con pleno, capturado y disponible; conteo por estado; serie acumulada; columnas nuevas de la
// auditoría con búsqueda `q`; simulador de la proyección con parámetros. Un campo que no llegó es null («Sin dato»), nunca 0.
describe("adaptadores del contrato 1.5.0 (gerencial)", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("formato: millones con 1 decimal y porcentaje con 1 decimal; null es «Sin dato»", () => {
    expect(formatoMillones(93_840_000)).toBe("$93,8 M");
    expect(formatoMillones(null)).toBe("Sin dato");
    expect(formatoPorcentaje(93.84)).toBe("93,8 %");
    expect(formatoPorcentaje(null)).toBe("Sin dato");
  });

  it("KpisGerenciales 1.5.0: corte, cascada completa, estados, departamentos, serie acumulada, riesgo, cobertura y ejecución", () => {
    const k = adaptarKpis(
      {
        anio: 2026,
        fechaCorte: "2026-12-10",
        totalPlacas: 120,
        sinPresupuesto: false,
        cascada: {
          presupuesto: 100,
          liquidadoPleno: 90,
          liquidado: 80,
          descuentoCapturado: 4,
          descuentoDisponible: 3,
          pagado: 60,
          pendiente: 20,
          moraRealizada: 2,
          moraEnCurso: 1,
          presupuestoProrrateado: true,
          companiasSinPresupuesto: 2,
        },
        conteoPorEstado: [
          { estado: "PAGADA_CON_DESCUENTO", placas: 50 },
          { estado: "PENDIENTE", placas: 10 },
        ],
        deudaSinCuantificar: { vigencias: 4, placas: 3 },
        porDepartamento: [{ departamento: { codigo: "05", nombre: "Antioquia" }, placas: 40, liquidadoPleno: 30, liquidado: 28, pagado: 20, descuentoCapturado: 2, pendiente: 8 }],
        serieMensual: [{ mes: "2026-01", liquidadoPlenoAcum: 10, pagadoAcum: 4, pagadoInformadoAcum: 3, pagadoInferidoAcum: 1 }],
        riesgoInminente: { placas: 12, total: 14, descuento: 1 },
        cobertura: { cubiertas: 60, activas: 120, porcentaje: 50 },
        ejecucion: { presupuesto: 100, comprometido: 80, porcentaje: 80, holgura: 20 },
        costoPromedio: 2.5,
        costoPromedioPorEnergia: [{ grupo: "ELECTRICO", placas: 5, promedio: 1.5 }],
        costoPromedioPorAntiguedad: [{ grupo: "0-2", placas: 7, promedio: 3 }],
        kpis: [],
      },
      2026,
    );
    expect(k).toMatchObject({ fechaCorte: "2026-12-10", totalPlacas: 120, presupuesto: 100 });
    expect(k.cascada).toMatchObject({ liquidadoPleno: 90, liquidado: 80, descuentoCapturado: 4, descuentoDisponible: 3, moraRealizada: 2, moraEnCurso: 1, presupuestoProrrateado: true, companiasSinPresupuesto: 2 });
    expect(k.conteoPorEstado).toEqual([
      { estado: "PAGADA_CON_DESCUENTO", placas: 50 },
      { estado: "PENDIENTE", placas: 10 },
    ]);
    expect(k.deudaSinCuantificar).toEqual({ vigencias: 4, placas: 3 });
    expect(k.porDepartamento[0]).toEqual({ codigo: "05", nombre: "Antioquia", placas: 40, liquidadoPleno: 30, liquidado: 28, pagado: 20, descuentoCapturado: 2, pendiente: 8 });
    expect(k.serieMensual[0]).toEqual({ mes: "2026-01", liquidadoPlenoAcum: 10, pagadoAcum: 4, pagadoInformadoAcum: 3, pagadoInferidoAcum: 1 });
    expect(k.riesgoInminente).toEqual({ placas: 12, total: 14, descuento: 1 });
    expect(k.cobertura).toEqual({ cubiertas: 60, activas: 120, porcentaje: 50 });
    expect(k.ejecucion).toEqual({ presupuesto: 100, comprometido: 80, porcentaje: 80, holgura: 20 });
    expect(k.costoPromedio).toBe(2.5);
    expect(k.costoPromedioPorEnergia).toEqual([{ grupo: "ELECTRICO", placas: 5, promedio: 1.5 }]);
    expect(k.costoPromedioPorAntiguedad).toEqual([{ grupo: "0-2", placas: 7, promedio: 3 }]);
  });

  it("KpisGerenciales 1.4.0 (campos 1.5.0 sin llegar): null, nunca 0", () => {
    const k = adaptarKpis({ anio: 2026, sinPresupuesto: true, cascada: { liquidado: 80, descuentoInformado: 5, pagado: 60, pendiente: 20 }, kpis: [] }, 2026);
    expect(k.fechaCorte).toBeNull();
    expect(k.totalPlacas).toBeNull();
    expect(k.cascada).toMatchObject({ liquidadoPleno: null, descuentoCapturado: null, descuentoDisponible: null, moraRealizada: null, moraEnCurso: null, presupuestoProrrateado: false, companiasSinPresupuesto: null });
    expect(k.riesgoInminente).toBeNull();
    expect(k.cobertura).toBeNull();
    expect(k.ejecucion).toBeNull();
    expect(k.deudaSinCuantificar).toBeNull();
    expect(k.conteoPorEstado).toEqual([]);
  });

  it("DescuentosGerenciales 1.5.0: días y descuento informado por recibo, agrupados y ordenados por urgencia; ventana real", () => {
    const d = adaptarDescuentos({
      fechaCorte: "2026-12-10",
      totalPlacas: 30,
      ventanaDias: 20,
      porDepartamento: [],
      recibosPorVencer: [
        { placa: "AAA111", departamento: { codigo: "05", nombre: "Antioquia" }, fechaLimite: "2026-12-28", dias: 18, total: 1000, descuentoInformado: 100 },
        { placa: "BBB222", departamento: { codigo: "68", nombre: "Santander" }, fechaLimite: "2026-12-14", dias: 4, total: 500, descuentoInformado: null },
        { placa: "CCC333", departamento: { codigo: "05", nombre: "Antioquia" }, fechaLimite: "2026-12-28", dias: 18, total: 2000, descuentoInformado: 50 },
      ],
    });
    expect(d).toMatchObject({ fechaCorte: "2026-12-10", totalPlacas: 30, ventanaDias: 20 });
    expect(d.recibosPorVencer).toEqual([
      { departamento: "Santander", placas: 1, fechaLimite: "2026-12-14", dias: 4, totalADesembolsar: 500, descuentoInformado: null },
      { departamento: "Antioquia", placas: 2, fechaLimite: "2026-12-28", dias: 18, totalADesembolsar: 3000, descuentoInformado: 150 },
    ]);
  });

  it("ComposicionFlota 1.5.0: vehículos gravados, promedio por vehículo y matriz servicio × energía", () => {
    const c = adaptarComposicion({
      atributosDisponibles: true,
      fechaCorte: "2026-12-10",
      totalPlacas: 10,
      porDepartamento: [],
      porServicio: [{ clave: "PARTICULAR", etiqueta: "Particular", placas: 8, total: 4000, placasGravadas: 7, promedioPorVehiculo: 571 }],
      porEnergia: [{ clave: "ELECTRICO", etiqueta: "Eléctrico", placas: 2, total: null }],
      porAntiguedad: [],
      matrizServicioEnergia: [{ servicio: "PARTICULAR", energia: "ELECTRICO", placas: 2, avaluoPromedio: 90, impuestoPromedio: 1, total: 2 }],
    });
    expect(c).toMatchObject({ fechaCorte: "2026-12-10", totalPlacas: 10 });
    expect(c.porServicio[0]).toMatchObject({ clave: "PARTICULAR", placasGravadas: 7, promedioPorVehiculo: 571 });
    expect(c.porEnergia?.[0]).toMatchObject({ total: null, placasGravadas: null, promedioPorVehiculo: null });
    expect(c.matrizServicioEnergia).toEqual([{ servicio: "PARTICULAR", energia: "ELECTRICO", placas: 2, avaluoPromedio: 90, impuestoPromedio: 1, total: 2 }]);
  });

  it("ObligacionAuditoria 1.5.0: pleno, avalúo, servicio, energía, antigüedad y diferencia con su tipo", () => {
    const f = adaptarAuditoria({
      id: "o1",
      placa: "ABC123",
      vigencia: 2026,
      departamento: { codigo: "05", nombre: "Antioquia" },
      estado: "PAGADA",
      fuentePago: "PORTAL",
      totalInicial: 900,
      totalUltimo: 0,
      valorPagado: 880,
      impuestoPleno: 1000,
      avaluo: 50_000_000,
      servicio: "PARTICULAR",
      energia: "HIBRIDO",
      antiguedad: "3",
      diferencia: 120,
      tipoDiferencia: "AHORRO",
      reglaCierre: "PAZ_Y_SALVO",
      aperturaEn: "2026-03-01T15:00:00Z",
      cierreEn: null,
      aperturaItemId: "I8",
      cierreItemId: null,
    });
    expect(f).toMatchObject({ impuestoPleno: 1000, totalInicial: 900, valorPagado: 880, avaluo: 50_000_000, servicio: "PARTICULAR", energia: "HIBRIDO", antiguedad: "3", diferencia: 120, tipoDiferencia: "AHORRO" });
    const vieja = adaptarAuditoria({ id: "o2", placa: "XYZ789", vigencia: 2026, estado: "ABIERTA", aperturaEn: "2026-03-01T15:00:00Z", aperturaItemId: "I1" });
    expect(vieja).toMatchObject({ impuestoPleno: null, avaluo: null, diferencia: null, tipoDiferencia: null });
  });

  it("obtenerAuditoria: listado sin placa con búsqueda q, filtros nuevos y paginación; la exportación lleva los mismos filtros", async () => {
    const urls: URL[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (u: RequestInfo | URL) => {
        urls.push(new URL(String(u), "http://app"));
        return Response.json({ items: [], total: 0, page: 2, pageSize: 20 });
      }),
    );
    const filtros = { anio: 2026, departamento: "05", servicio: "PARTICULAR", antiguedad: "0-2", estado: "ABIERTA", energia: null };
    await obtenerAuditoria(filtros, "abc", 2, 20);
    const p = urls[0].searchParams;
    expect(p.get("q")).toBe("abc");
    expect(p.has("placa")).toBe(false);
    expect([p.get("departamento"), p.get("servicio"), p.get("antiguedad"), p.get("estado"), p.get("page"), p.get("pageSize")]).toEqual(["05", "PARTICULAR", "0-2", "ABIERTA", "2", "20"]);
    const exportar = new URL(urlExportarAuditoria("excel", filtros, "abc", null), "http://app").searchParams;
    expect([exportar.get("q"), exportar.get("servicio"), exportar.get("antiguedad"), exportar.get("estado")]).toEqual(["abc", "PARTICULAR", "0-2", "ABIERTA"]);
  });

  it("obtenerProyeccion: parámetros del simulador y filtros; adapta cierre, variación, energía y acantilado eco", async () => {
    const urls: URL[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (u: RequestInfo | URL) => {
        urls.push(new URL(String(u), "http://app"));
        return Response.json({
          anio: 2027,
          cierreActual: 100,
          escenarios: [
            { escenario: "BASE", nombre: "IPC 4,5 %", total: 110, variacionVsCierre: 10 },
            { escenario: "SIMULADO", nombre: "IPC 4,5 % simulado", ipc: 4.5, total: 111, variacionVsCierre: 11 },
          ],
          placasSinDatoServicio: 2,
          porEnergia: [{ energia: "ELECTRICO", actual: 5, proyectado: 7 }],
          vehiculosAcantiladoEco: [{ placa: "ECO123", energia: "HIBRIDO" }],
          ahorroBeneficios: 3,
        });
      }),
    );
    const p = await obtenerProyeccion(2027, { anio: 2026, departamento: "11", servicio: "PARTICULAR", estado: "ABIERTA" }, { ipc: 4.5, vehiculosNuevos: 25, porcentajeElectricos: 40 });
    const q = urls[0].searchParams;
    expect([q.get("anio"), q.get("ipc"), q.get("vehiculosNuevos"), q.get("porcentajeElectricos"), q.get("departamento"), q.get("servicio")]).toEqual(["2027", "4.5", "25", "40", "11", "PARTICULAR"]);
    expect(p).toMatchObject({ cierreActual: 100, ahorroBeneficios: 3, porEnergia: [{ energia: "ELECTRICO", actual: 5, proyectado: 7 }], vehiculosAcantiladoEco: [{ placa: "ECO123" }] });
    expect(q.has("estado")).toBe(false);
    expect(p.escenarios[0]).toMatchObject({ clave: "base", nombre: "IPC 4,5 %", total: 110, variacionVsCierre: 10 });
    expect(p.escenarios[1]).toMatchObject({ clave: "simulado", ipc: 4.5, total: 111 });
    expect(p.placasSinDatoServicio).toBe(2);
    expect(adaptarProyeccion({ anio: 2027, escenarios: [] }, 2027)).toMatchObject({ cierreActual: null, ahorroBeneficios: null, porEnergia: [], vehiculosAcantiladoEco: [] });
  });
});

// impuestos.v1 1.6.0: situación por placa, resumen de indicadores y motivo de vigencia no liquidable.
// Uso de ejemplo: await resumenPlacas({ origen: "todas", departamento: "25" }, { empresa }) → ResumenPlacas.
describe("contrato 1.6.0 — situación, resumen y proceso fiscal", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("PlacaFlota: situacion, situacionTotal y ultimaFallida; sin ellos (backend viejo) valores seguros", () => {
    expect(adaptarPlaca({ placa: "ABC123", origenes: ["LOTE"], situacion: "CON_DEUDA", situacionTotal: 884000, ultimaFallida: true })).toMatchObject({
      situacion: "CON_DEUDA",
      situacionTotal: 884000,
      ultimaFallida: true,
    });
    expect(adaptarPlaca({ placa: "ABC123", origenes: ["LOTE"] })).toMatchObject({ situacion: null, situacionTotal: null, ultimaFallida: false });
    expect(adaptarPlaca({ placa: "ABC123", origenes: ["LOTE"], situacion: "", situacionTotal: "x", ultimaFallida: "si" })).toMatchObject({
      situacion: null,
      situacionTotal: null,
      ultimaFallida: false,
    });
  });

  it("queryPlacas lleva situacion y departamento; sin situacion no se manda", () => {
    const q = new URLSearchParams(queryPlacas({ origen: "todas", situacion: "COACTIVO", departamento: "25", page: 1, pageSize: 20 }));
    expect([q.get("situacion"), q.get("departamento")]).toEqual(["COACTIVO", "25"]);
    expect(new URLSearchParams(queryPlacas({ origen: "todas", situacion: null, page: 1, pageSize: 20 })).has("situacion")).toBe(false);
  });

  it("resumenPlacas: GET /liquidaciones/placas/resumen con origen y departamento; adapta los grupos", async () => {
    const fetchMock = vi.fn(async () =>
      Response.json({
        conDeuda: { placas: 174, total: 346149333, sinValor: 121 },
        coactivo: { placas: 8 },
        alDia: { placas: 2291 },
        sinObligacion: { placas: 3 },
        sinInformacion: { placas: 373 },
        noAplica: { placas: 1117 },
        departamentos: [{ codigo: "25", nombre: "CUNDINAMARCA", placas: 1756 }],
      }),
    );
    vi.stubGlobal("fetch", fetchMock);
    expect(RUTAS_FLOTA.resumenPlacas).toBe("/liquidaciones/placas/resumen");
    const r = await resumenPlacas({ origen: "express", departamento: "25" }, { empresa: "e-9" });
    const url = new URL(String((fetchMock.mock.calls[0] as unknown[])[0]), "http://app");
    expect(url.pathname).toBe("/api/v1/impuestos/liquidaciones/placas/resumen");
    expect([url.searchParams.get("origen"), url.searchParams.get("departamento"), url.searchParams.get("empresa")]).toEqual(["express", "25", "e-9"]);
    expect(r).toEqual({
      conDeuda: { placas: 174, total: 346149333, sinValor: 121 },
      coactivo: { placas: 8 },
      alDia: { placas: 2291 },
      sinObligacion: { placas: 3 },
      sinInformacion: { placas: 373 },
      noAplica: { placas: 1117 },
      departamentos: [{ codigo: "25", nombre: "CUNDINAMARCA", placas: 1756 }],
    });
  });

  it("resumenPlacas: TODAS sin departamento no manda parámetros; grupos ausentes en 0, total ausente null", async () => {
    const fetchMock = vi.fn(async () => Response.json({ conDeuda: { placas: 2 } }));
    vi.stubGlobal("fetch", fetchMock);
    const r = await resumenPlacas({ origen: "todas", departamento: null });
    const url = new URL(String((fetchMock.mock.calls[0] as unknown[])[0]), "http://app");
    expect(url.search).toBe("");
    expect(r).toEqual({
      conDeuda: { placas: 2, total: null, sinValor: 0 },
      coactivo: { placas: 0 },
      alDia: { placas: 0 },
      sinObligacion: { placas: 0 },
      sinInformacion: { placas: 0 },
      noAplica: { placas: 0 },
      departamentos: [],
    });
  });

  it("vigencia de la ejecución: motivoNoLiquidable del portal; ausente → null", () => {
    const base = { numero: 1, itemId: "I1", liquidacion: { id: "L1", tipo: "INDIVIDUAL" }, disparo: "CARGA", iniciadoEn: "2026-12-10T15:00:00Z", estado: "EXITOSO", recibos: [] };
    const e = adaptarEjecucion({ ...base, vigencias: [{ periodo: 2023, noLiquidable: true, total: null, motivoNoLiquidable: "Proceso de cobro coactivo" }, { periodo: 2024 }] });
    expect(e.vigencias[0]).toMatchObject({ noLiquidable: true, totalAPagar: null, motivoNoLiquidable: "Proceso de cobro coactivo" });
    expect(e.vigencias[1].motivoNoLiquidable).toBeNull();
  });

  it("vigencia de la ejecución: procesosFiscales (1.6.0) con cada campo string|null; ausente → []", () => {
    const base = { numero: 1, itemId: "I1", liquidacion: { id: "L1", tipo: "INDIVIDUAL" }, disparo: "CARGA", iniciadoEn: "2026-12-10T15:00:00Z", estado: "EXITOSO", recibos: [] };
    const e = adaptarEjecucion({
      ...base,
      vigencias: [
        {
          periodo: 2023,
          procesosFiscales: [
            { codigo: "PF-1", descripcion: "Cobro coactivo", estado: "Abierto", resolucion: "R-77" },
            { codigo: 12, descripcion: "", estado: null },
          ],
        },
        { periodo: 2024 },
        { periodo: 2025, procesosFiscales: null },
      ],
    });
    expect(e.vigencias[0].procesosFiscales).toEqual([
      { codigo: "PF-1", descripcion: "Cobro coactivo", estado: "Abierto", resolucion: "R-77" },
      { codigo: null, descripcion: null, estado: null, resolucion: null },
    ]);
    expect(e.vigencias[1].procesosFiscales).toEqual([]);
    expect(e.vigencias[2].procesosFiscales).toEqual([]);
  });
});

// Uso de ejemplo: adaptarEjecucion({ ..., recibos: [{ tipo: "ESTADO_CUENTA" }] }).recibos[0].tipo → "ESTADO_CUENTA".
describe("HU14960 — TipoRecibo 1.8.0 en la ejecución", () => {
  it("los 4 tipos nuevos se conservan; uno desconocido sigue cayendo en VIGENCIA", () => {
    const tipos = ["HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION", "CONSTANCIA_CONSULTA", "PAZ_Y_SALVO", "CONSOLIDADO", "VIGENCIA", "RECIBO"];
    const e = adaptarEjecucion({
      numero: 1, itemId: "I1", liquidacion: { id: "L1", tipo: "INDIVIDUAL" }, disparo: "CARGA", iniciadoEn: "2026-12-10T15:00:00Z", estado: "EXITOSO", vigencias: [],
      recibos: tipos.map((tipo, i) => ({ id: `R${i}`, tipo, periodos: tipo === "NOTIFICACION" ? [2024] : [], estado: "GUARDADO" })),
    });
    expect(e.recibos.map((r) => r.tipo)).toEqual(["HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION", "CONSTANCIA_CONSULTA", "PAZ_Y_SALVO", "CONSOLIDADO", "VIGENCIA", "VIGENCIA"]);
    expect(e.recibos[2].periodos).toEqual(["2024"]);
  });
});
