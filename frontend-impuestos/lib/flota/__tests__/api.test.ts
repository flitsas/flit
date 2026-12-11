import { describe, expect, it } from "vitest";
import { adaptarAlerta, adaptarAuditoria, adaptarCobertura, adaptarComposicion, adaptarDescuentos, adaptarEjecucion, adaptarKpis, adaptarPlaca } from "@/lib/flota/api";

// Uso de ejemplo: adaptarPlaca(filaDelContrato) → PlacaFlota interna. Contrato: contracts/openapi/impuestos.v1.yaml 1.4.0
// (PlacaFlota, Ejecucion, CoberturaContactos, KpisGerenciales, DescuentosGerenciales, ComposicionFlota,
// ObligacionAuditoria, PaginaAlertas). Datos con placeholders.

describe("adaptadores del contrato 1.4.0", () => {
  it("PlacaFlota: origenes EXPRESS+LOTE → «AMBOS»; resultado → resultadoStatus; senalesActivas booleano", () => {
    const p = adaptarPlaca({ placa: "ABC123", origenes: ["LOTE", "EXPRESS"], resultado: "con_deuda", senalesActivas: true, departamento: { codigo: "05", nombre: "Antioquia" }, ejecuciones: 2, total: null });
    expect(p).toMatchObject({ origen: "AMBOS", resultadoStatus: "con_deuda", senalesActivas: 1, total: null, departamento: { codigo: "05", nombre: "Antioquia" } });
    expect(adaptarPlaca({ placa: "XYZ789", origenes: ["EXPRESS"] }).origen).toBe("EXPRESS");
  });

  it("Ejecucion: id itemId:numero, contacto, cambio de propietario y vigencias con fechaLimite y total (null ≠ 0)", () => {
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
    expect(e).toMatchObject({ id: "I1:2", statusMotivo: "excluido", resultadoStatus: "sin_obligacion", origenDireccion: "CONFIGURACION", contactoNombre: "Sede Antioquia", cambioPropietario: true });
    expect(e.vigencias[0]).toMatchObject({ periodo: "2026", totalAPagar: 884000, descuentos: null, vencimiento: "2026-12-20", otrosCargos: [{ descripcion: "Semaforización", monto: 1000 }] });
    expect(e.vigencias[0].senales?.[0]).toMatchObject({ tipo: "RECIBO_POR_VENCER", dias: 10 });
    expect(e.recibos[0]).toMatchObject({ tipo: "VIGENCIA", periodos: ["2026"] });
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
