import { readFileSync } from "node:fs";
import path from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import { MOTIVOS_FILA_PAGO, NOMBRES_KPI, adaptarAlerta, adaptarAuditoria, adaptarCobertura, adaptarComposicion, adaptarDescuentos, adaptarEjecucion, adaptarKpis, adaptarPlaca, adaptarReproceso, listarEjecucionesHasta } from "@/lib/flota/api";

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
    expect(d.recibosPorVencer).toEqual([{ departamento: "Antioquia", placas: 2, fechaLimite: "2026-12-16", totalADesembolsar: 1000 }]);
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
