import { describe, expect, it } from "vitest";
import { pedidoRespuestaDesdeCorreo, puedeConfirmarDesdeCorreo, type CorreoOrganismo } from "@/lib/buzon";
import { hrefCartas } from "@/lib/cartasVista";
import { armarRespuestaDp, erroresRespuestaDp, esSentidoRespuesta, puedeRegistrarRespuestaDp, vistaRespuestaDp, type DetalleParaDp } from "@/lib/dp";
import { etiquetasAplicadas, elegirResultadoDp, filtrosAParams, filtrosDeParams, FILTROS_VACIOS, RESULTADOS_DP, TEXTO_RESULTADO_DP } from "@/lib/filtros";
import { PASOS_GESTION, queryPasoGestion } from "@/lib/reportes";
import { resultadoDelDp } from "@/lib/timelineResumen";
import type { DetalleComparendo } from "@/lib/tipos";

// DP 2.0 (S4.4): el organismo contestó sin resolver lo pedido. No cierra nada: se sigue esperando y admite otra respuesta.
const fmt = (v: string | null | undefined) => `<${v}>`;
const conRespuesta = (sentido: string, estado = "Enviado", origen = "Operador"): DetalleParaDp => ({ dp: { estado, respuesta: { sentido, origen, respuestaFecha: "2026-11-20" } }, pago: null, fuentes: [] });

describe("registrar la respuesta", () => {
  it("«Sin respuesta de fondo» es un sentido más del formulario y viaja a la API", () => {
    const f = { radicadoOt: "R-1", fecha: "2026-11-20", sentido: "SinFondo" as const, archivo: new File(["%PDF"], "r.pdf", { type: "application/pdf" }) };
    expect(erroresRespuestaDp(f, "2026-11-04", "2026-11-21")).toEqual([]);
    expect(armarRespuestaDp(f).get("sentido")).toBe("SinFondo");
    expect(pedidoRespuestaDesdeCorreo("m1", "a1", " R-1 ", "2026-11-20", "SinFondo")).toEqual({ correoId: "m1", archivoId: "a1", radicadoOt: "R-1", fecha: "2026-11-20", sentido: "SinFondo" });
  });

  it("solo son sentidos los que una persona puede registrar", () => {
    expect(["Favorable", "Desfavorable", "SinFondo"].every(esSentidoRespuesta)).toBe(true);
    expect([null, undefined, "", "FavorablePorConfirmar"].some(esSentidoRespuesta)).toBe(false);
  });

  it("después de una sin fondo se puede registrar otra; la que resuelve no se reemplaza", () => {
    expect(puedeRegistrarRespuestaDp(conRespuesta("SinFondo"))).toBe(true);
    expect(puedeRegistrarRespuestaDp(conRespuesta("Desfavorable", "Respondido"))).toBe(false);
    expect(puedeRegistrarRespuestaDp(conRespuesta("SinFondo", "EnvioFallido"))).toBe(false);
  });

  it("el correo clasificado como «Otro» se puede registrar si la lectura sugiere «Sin respuesta de fondo»", () => {
    const correo = (sentidoSugerido: string | null) => ({ clasificacion: "Otro", sentidoSugerido, adjuntos: [{ archivoId: "a1", nombre: "r.pdf" }] }) as unknown as CorreoOrganismo;
    expect(puedeConfirmarDesdeCorreo(correo("SinFondo"))).toBe(true);
    expect(puedeConfirmarDesdeCorreo(correo(null))).toBe(false);
  });
});

describe("mostrarla", () => {
  it("el panel del detalle sabe que sigue esperando", () => {
    expect(vistaRespuestaDp(conRespuesta("SinFondo"), fmt)).toMatchObject({ sinFondo: true, porConfirmar: false, estado: null });
    expect(vistaRespuestaDp(conRespuesta("Favorable", "Respondido"), fmt)?.sinFondo).toBe(false);
  });

  it("la línea de tiempo no la da por respondida ni le pone ahorro", () => {
    const d = (sentido: string) => ({ dp: { estado: "Enviado", fechaRadicacion: "2026-11-04T15:00:00Z", valorAlRadicar: 522900, respuesta: { sentido, respuestaFecha: "2026-11-20" } } }) as unknown as DetalleComparendo;
    expect(resultadoDelDp(d("SinFondo"))).toMatchObject({ estado: "Sin respuesta de fondo", tono: "warning", sigueEsperando: true, ahorro: null, dias: 16 });
    expect(resultadoDelDp(d("Favorable"))).toMatchObject({ sigueEsperando: false, ahorro: 522900 });
  });

  it("tiene su paso en el embudo de gestión, que abre la bandeja con ese estado", () => {
    expect(PASOS_GESTION.RespuestaSinFondo).toBe("Sin respuesta de fondo");
    expect(queryPasoGestion("RespuestaSinFondo")).toEqual({ estadoProceso: "RespuestaSinFondo" });
  });
});

describe("filtrar la bandeja", () => {
  it("«Sin respuesta de fondo» se elige, viaja en la URL y vuelve", () => {
    const f = elegirResultadoDp(FILTROS_VACIOS, "SinFondo");
    expect(f).toMatchObject({ resultadoDp: "SinFondo", activos: "activos" });
    const p = filtrosAParams(f);
    expect(p.get("resultadoDp")).toBe("SinFondo");
    expect(filtrosDeParams(p).filtros.resultadoDp).toBe("SinFondo");
    expect(etiquetasAplicadas(f).map((e) => e.texto)).toContain("Resultado del DP: Sin respuesta de fondo");
  });

  it("cada resultado tiene su texto, y el que incluye las sin fondo dice que se está esperando", () => {
    expect(RESULTADOS_DP.every((r) => !!TEXTO_RESULTADO_DP[r])).toBe(true);
    expect(TEXTO_RESULTADO_DP.SinRespuesta).toBe("Esperando respuesta");
  });
});

describe("hrefCartas", () => {
  it("abre la lista con el filtro de la tarjeta y la empresa del SuperAdmin", () => {
    const empresa = "11111111-1111-4111-8111-111111111111";
    expect(hrefCartas(null)).toBe("/cartas");
    expect(hrefCartas(null, "porRadicar")).toBe("/cartas?estado=PorRadicar");
    expect(hrefCartas(null, "vencidas")).toBe("/cartas?vencidas=true");
    expect(hrefCartas(empresa, "porConfirmar")).toBe(`/cartas?empresa=${empresa}&porConfirmar=true`);
  });
});
