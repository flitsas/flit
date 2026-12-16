import { describe, expect, it } from "vitest";
import { puedeRegistrarRespuestaDp, vistaRespuestaDp, type DetalleParaDp } from "@/lib/dp";
import { estadoProceso, resultadoDp } from "@/lib/etiquetas";
import { elegirResultadoDp, etiquetasAplicadas, FILTROS_VACIOS, filtrosAParams, filtrosDeParams } from "@/lib/filtros";
import { ahorroPorConfirmarCorto, PASOS_GESTION, queryPasoGestion, textoPorConfirmar } from "@/lib/reportes";

// Frente 2 (HU #15034 y #15035): el favorable automático queda «por confirmar» hasta que se confirme.
const fmt = (v: string | null | undefined) => (v ? `«${v}»` : "—");
const base = (respuesta: NonNullable<DetalleParaDp["dp"]>["respuesta"], extra: Partial<NonNullable<DetalleParaDp["dp"]>> = {}, d: Partial<DetalleParaDp> = {}): DetalleParaDp => ({
  dp: { estado: respuesta ? "Respondido" : "Enviado", respuesta, ...extra },
  pago: null,
  fuentes: [],
  ...d,
});
const automatica = (sentido: string, mas: Record<string, unknown> = {}) => ({ sentido, origen: "AutomaticaDesaparicion", respuestaFecha: "2026-11-07", ...mas });

describe("vistaRespuestaDp", () => {
  it("por confirmar: estado amarillo, origen con fecha, verificación de pago y cuándo se confirma", () => {
    const v = vistaRespuestaDp(base(automatica("FavorablePorConfirmar"), { verificacionPagoAl: "2026-12-11" }), fmt)!;
    expect(v.porConfirmar).toBe(true);
    expect(v.estado).toEqual({ texto: "Por confirmar", tono: "warning" });
    expect(v.origen).toBe("El comparendo dejó de aparecer en la fuente el «2026-11-07»");
    expect(v.verificacionPago).toBe("Sin pago registrado · información al «2026-12-11»");
    expect(v.seConfirma).toBe("Cuando lo hayamos revisado 3 veces, siga sin aparecer y no tenga pago");
  });

  it("sin fecha de la respuesta usa la ausencia más reciente de las fuentes; sin fecha del dato no la inventa", () => {
    const d = base(automatica("FavorablePorConfirmar", { respuestaFecha: null }), {}, { fuentes: [{ ausenteDesde: "2026-11-01" }, { ausenteDesde: "2026-11-05" }, { ausenteDesde: null }] });
    const v = vistaRespuestaDp(d, fmt)!;
    expect(v.origen).toContain("«2026-11-05»");
    expect(v.verificacionPago).toBe("Sin pago registrado");
  });

  it("con pago registrado lo dice con su fecha", () => {
    const v = vistaRespuestaDp(base(automatica("FavorablePorConfirmar"), {}, { pago: { fechaPago: "2026-12-01" } }), fmt)!;
    expect(v.verificacionPago).toBe("Pago registrado el «2026-12-01»");
  });

  it("confirmado por el sistema: sin distintivo amarillo, con la fecha y el motivo", () => {
    const v = vistaRespuestaDp(base(automatica("Favorable", { confirmadaEn: "2026-11-12", confirmacionMotivo: "lleva 5 días sin aparecer y sin pago", confirmadaPorSistema: true })), fmt)!;
    expect(v.porConfirmar).toBe(false);
    expect(v.estado).toBeNull();
    expect(v.origen).toBe("Confirmado por el sistema el «2026-11-12»: lleva 5 días sin aparecer y sin pago");
    const aMano = vistaRespuestaDp(base(automatica("Favorable", { confirmadaEn: "2026-11-13", confirmacionMotivo: "El organismo lo archivó", confirmadaPorSistema: false })), fmt)!;
    expect(aMano.origen).toBe("Confirmado por un usuario el «2026-11-13»: El organismo lo archivó");
    expect(v.seConfirma).toBeNull();
  });

  it("registrada por una persona: sin verificación de pago", () => {
    const v = vistaRespuestaDp(base({ sentido: "Desfavorable", origen: "Usuario", respuestaFecha: "2026-11-20" }), fmt)!;
    expect(v.automatica).toBe(false);
    expect(v.origen).toBe("Registrada por un usuario");
    expect(v.verificacionPago).toBeNull();
  });

  it("sin DP o sin respuesta no hay vista", () => {
    expect(vistaRespuestaDp({ dp: null, pago: null, fuentes: [] }, fmt)).toBeNull();
    expect(vistaRespuestaDp(base(null), fmt)).toBeNull();
  });
});

describe("puedeRegistrarRespuestaDp", () => {
  it("manda lo que diga la API", () => {
    expect(puedeRegistrarRespuestaDp(base(automatica("FavorablePorConfirmar"), { puedeRegistrarRespuesta: false }))).toBe(false);
    expect(puedeRegistrarRespuestaDp(base(null, { puedeRegistrarRespuesta: true, estado: "EnvioFallido" }))).toBe(true);
  });

  it("sin el dato: enviado sin respuesta o con respuesta automática, nunca sobre la de una persona", () => {
    expect(puedeRegistrarRespuestaDp(base(null))).toBe(true);
    expect(puedeRegistrarRespuestaDp(base(null, { estado: "EnvioFallido" }))).toBe(false);
    expect(puedeRegistrarRespuestaDp(base(automatica("FavorablePorConfirmar")))).toBe(true);
    expect(puedeRegistrarRespuestaDp(base(automatica("Favorable")))).toBe(true);
    expect(puedeRegistrarRespuestaDp(base({ sentido: "Favorable", origen: "Usuario", respuestaFecha: "2026-11-20" }))).toBe(false);
  });
});

describe("etiquetas, filtro y cifras del por confirmar", () => {
  it("amarillo en el sentido y en el estado de la bandeja; el verde queda para lo confirmado", () => {
    expect(resultadoDp("FavorablePorConfirmar")).toEqual({ texto: "Favorable por confirmar", tono: "warning" });
    expect(estadoProceso("RespuestaPorConfirmar")).toEqual({ texto: "Respuesta OT: favorable por confirmar", tono: "warning" });
    expect(resultadoDp("Favorable").tono).toBe("success");
  });

  it("el filtro «Resultado del DP: Por confirmar» viaja en la URL y se lee de vuelta", () => {
    const p = filtrosAParams({ ...FILTROS_VACIOS, resultadoDp: "PorConfirmar" });
    expect(p.get("resultadoDp")).toBe("PorConfirmar");
    expect(filtrosDeParams(p).filtros.resultadoDp).toBe("PorConfirmar");
    expect(etiquetasAplicadas({ ...FILTROS_VACIOS, resultadoDp: "PorConfirmar" }).map((e) => e.texto)).toContain("Resultado del DP: Favorable por confirmar");
  });

  it("elegir «Por confirmar» pide también los inactivos (desaparecieron de la fuente); lo demás no cambia «activos»", () => {
    expect(elegirResultadoDp(FILTROS_VACIOS, "PorConfirmar")).toMatchObject({ resultadoDp: "PorConfirmar", activos: "todos" });
    expect(elegirResultadoDp({ ...FILTROS_VACIOS, activos: "inactivos" }, "PorConfirmar").activos).toBe("inactivos");
    expect(elegirResultadoDp(FILTROS_VACIOS, "Favorable").activos).toBe("activos");
  });

  it("embudo de gestión: paso «Favorable por confirmar» que abre la bandeja con activos e inactivos", () => {
    expect(PASOS_GESTION.RespuestaPorConfirmar).toBe("Favorable por confirmar");
    expect(queryPasoGestion("RespuestaPorConfirmar")).toEqual({ estadoProceso: "RespuestaPorConfirmar", activos: "todos" });
    expect(queryPasoGestion("RespuestaFavorable")).toEqual({ estadoProceso: "RespuestaFavorable" });
  });

  it("«+N por confirmar» solo cuando hay", () => {
    expect(textoPorConfirmar(1)).toBe("+1 por confirmar");
    expect(textoPorConfirmar(0)).toBe("");
    expect(textoPorConfirmar(undefined)).toBe("");
    expect(ahorroPorConfirmarCorto(633111)).toMatch(/^\+ \$.* por confirmar$/);
    expect(ahorroPorConfirmarCorto(0)).toBe("");
  });
});
