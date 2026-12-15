import { describe, expect, it } from "vitest";
import { botonDelPaso, contextoDelPaso } from "@/lib/siguientePaso";
import { agruparEventos, resultadoDelDp } from "@/lib/timelineResumen";
import type { DetalleComparendo, EventoTimeline } from "@/lib/tipos";

const caps = { derechosPeticion: true, consultaContraventor: true, cambioContraventor: true, ocr: false, reportes: false };
const ses = (permisos: string[], c = caps) => ({ usuario: { id: "u", email: "e", esSuperAdmin: false }, permisos, empresa: { id: "e", nombre: null, capacidades: c } });
const ev = (id: string, tipo: string, descripcion = "x", relacionadoId: string | null = null) => ({ id, tipo, descripcion, relacionadoId }) as EventoTimeline;
const fmt = (v: string | null | undefined) => `<${v}>`;

describe("botonDelPaso", () => {
  it("pide permiso y capacidad según la acción; solo lectura y sin sección no llevan botón", () => {
    expect(botonDelPaso("SolicitarCambioDescuento", "Contraventor", ses(["comparendos.cambio_contraventor.solicitar"]), false)?.destino).toBe("cambio");
    expect(botonDelPaso("SolicitarCambioDescuento", "Contraventor", ses(["comparendos.cambio_contraventor.solicitar"], { ...caps, cambioContraventor: false }), false)).toBeNull();
    expect(botonDelPaso("AsignarConductor", "Contraventor", ses([]), false)).toBeNull();
    expect(botonDelPaso("AsignarConductor", "Contraventor", ses(["comparendos.contraventor.asignar"]), false)?.destino).toBe("contraventor");
    expect(botonDelPaso("CobroCoactivo", "Pago", ses([]), false)?.destino).toBe("pago");
    expect(botonDelPaso("CobroCoactivo", "Pago", ses([]), true)).toBeNull();
    expect(botonDelPaso("SinPendientes", "Ninguna", ses([]), false)).toBeNull();
  });
});

describe("contextoDelPaso", () => {
  const d = (codigo: string, extra: object = {}) =>
    ({ siguientePaso: { codigo, dias: 2 }, situacion: { finDescuentoVigente: "2026-12-17" }, dp: { radicado: "DP-1", fechaLimiteRespuestaOt: "2026-11-25" }, ...extra }) as unknown as DetalleComparendo;
  it("solo suma hechos que el texto no dice", () => {
    expect(contextoDelPaso(d("SolicitarCambioDescuento"), fmt)).toBe("El descuento termina el <2026-12-17>.");
    expect(contextoDelPaso(d("OrganismoSinResponder"), fmt)).toBe("El plazo de respuesta venció el <2026-11-25>.");
    expect(contextoDelPaso(d("ReintentarEnvioDp"), fmt)).toBe("Derecho de petición DP-1.");
    expect(contextoDelPaso(d("SinPendientes"), fmt)).toBeNull();
  });
});

describe("agruparEventos", () => {
  it("une solo consecutivos agrupables", () => {
    expect(agruparEventos([]).length).toBe(0);
    const g = agruparEventos([ev("1", "DatosActualizados"), ev("2", "DatosActualizados"), ev("3", "DpEnviado"), ev("4", "DatosActualizados")]);
    expect(g.map((x) => x.eventos.length)).toEqual([2, 1, 1]);
    expect(agruparEventos([ev("1", "ComunicacionEstado", "Entregado"), ev("2", "ComunicacionEstado", "Rebotado")]).length).toBe(2);
    expect(agruparEventos([ev("1", "ComunicacionEstado", "Abierto", "m1"), ev("2", "ComunicacionEstado", "Abierto", "m2")]).length).toBe(2);
    expect(agruparEventos([ev("1", "AvisoEnviado"), ev("2", "AvisoEnviado")]).length).toBe(2);
    expect(agruparEventos([ev("1", "DpEnviado"), ev("2", "DpEnviado")]).length).toBe(2);
  });
});

describe("resultadoDelDp", () => {
  const dp = (o: object) => ({ dp: { estado: "Respondido", fechaRadicacion: "2026-11-04T15:00:00Z", valorAlRadicar: 100, respuesta: null, ...o } }) as unknown as DetalleComparendo;
  it("estados y ahorro solo con el favorable confirmado", () => {
    expect(resultadoDelDp({ dp: null } as DetalleComparendo)).toBeNull();
    expect(resultadoDelDp(dp({ estado: "EnvioFallido" }))?.tono).toBe("danger");
    expect(resultadoDelDp(dp({ estado: "Enviado" }))?.estado).toBe("Enviado, sin respuesta");
    expect(resultadoDelDp(dp({ estado: "Borrador" }))?.estado).toBe("Borrador");
    const r = (sentido: string, v = 100) => resultadoDelDp(dp({ valorAlRadicar: v, respuesta: { sentido, respuestaFecha: "2026-11-06T15:00:00Z" } }))!;
    expect(r("Desfavorable").ahorro).toBeNull();
    expect(r("Favorable").ahorro).toBe(100);
    expect(r("Favorable", 0).ahorro).toBeNull();
    expect(r("Favorable").dias).toBe(2);
  });
});
