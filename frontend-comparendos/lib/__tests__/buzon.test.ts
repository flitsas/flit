import { describe, expect, it } from "vitest";
import { aprendizajeDominio, dominioRemitente, busquedaCandidatosValida, unirCandidatos, CLASIFICACION_CORREO, METODO_ASOCIACION, clasificacionCorreo, ordenarCorreos, pedidoRespuestaDesdeCorreo, puedeConfirmarDesdeCorreo, textoAsociacion, type CorreoOrganismo } from "@/lib/buzon";
import { erroresRespuestaDp } from "@/lib/dp";

// Épica #14915 (HU #15043 y #15044): la respuesta del organismo que llega por correo.
const correo = (mas: Partial<CorreoOrganismo> = {}): CorreoOrganismo => ({
  id: "m1",
  remitente: "Sede Electrónica · Organismo",
  asunto: "Respuesta radicado 202510317498",
  recibidoEn: "2026-12-08T15:15:00Z",
  clasificacion: "RespuestaFondo",
  metodoAsociacion: "RadicadoOrganismo",
  confianza: 0.92,
  sentidoSugerido: "Favorable",
  adjuntos: [{ archivoId: "a1", nombre: "respuesta-organismo.pdf" }],
  cuerpo: null,
  ...mas,
});

describe("textos del correo del organismo", () => {
  it("dice con qué pista se asoció y la coincidencia en palabras", () => {
    expect(textoAsociacion("RadicadoOrganismo", 0.92)).toBe("Radicado del organismo · coincidencia alta");
    expect(textoAsociacion("Placa", 0.7)).toBe("Placa · coincidencia media");
    expect(textoAsociacion("RemitenteYFecha", 0.3)).toBe("Remitente del organismo y fecha · coincidencia baja");
    expect(textoAsociacion("Manual", 1)).toBe("Asignado a mano");
    expect(textoAsociacion(null, null)).toBeNull();
  });

  it("clasificación con etiqueta; un valor desconocido sale tal cual", () => {
    expect(clasificacionCorreo("RespuestaFondo").texto).toBe("Respuesta de fondo");
    expect(clasificacionCorreo("EnEstudio").tono).toBe("warning");
    expect(clasificacionCorreo("Nuevo")).toEqual({ texto: "Nuevo", tono: "neutral" });
  });

  it("ningún texto nombra proveedores ni tecnología", () => {
    const textos = [...Object.values(CLASIFICACION_CORREO).map((e) => e.texto), ...Object.values(METODO_ASOCIACION)].join(" ");
    expect(textos).not.toMatch(/\bIA\b|Graph|Microsoft|Anthropic|Verifik|SmartCloud|modelo|OCR|API/i);
  });
});

describe("confirmar desde el correo", () => {
  it("solo con PDF y un sentido que el formulario acepta", () => {
    expect(puedeConfirmarDesdeCorreo(correo())).toBe(true);
    expect(puedeConfirmarDesdeCorreo(correo({ adjuntos: [] }))).toBe(false);
    expect(puedeConfirmarDesdeCorreo(correo({ sentidoSugerido: null }))).toBe(false);
    expect(puedeConfirmarDesdeCorreo(correo({ sentidoSugerido: "FavorablePorConfirmar" }))).toBe(false);
  });

  it("primero la respuesta de fondo, luego en estudio, luego lo demás; dentro, la más reciente", () => {
    const lista = ordenarCorreos([
      correo({ id: "acuse", clasificacion: "AcuseEntrega", recibidoEn: "2026-12-09T10:00:00Z" }),
      correo({ id: "estudio", clasificacion: "EnEstudio", recibidoEn: "2026-12-01T10:00:00Z" }),
      correo({ id: "fondo-viejo", recibidoEn: "2026-12-02T10:00:00Z" }),
      correo({ id: "fondo-nuevo", recibidoEn: "2026-12-05T10:00:00Z" }),
    ]);
    expect(lista.map((c) => c.id)).toEqual(["fondo-nuevo", "fondo-viejo", "estudio", "acuse"]);
  });

  it("arma el PedidoRespuestaDesdeCorreo con el radicado sin espacios", () => {
    expect(pedidoRespuestaDesdeCorreo("m1", "a1", "  RAD-77 ", "2026-12-08", "Favorable")).toEqual({ correoId: "m1", archivoId: "a1", radicadoOt: "RAD-77", fecha: "2026-12-08", sentido: "Favorable" });
  });

  it("con el PDF del correo no se exige subir archivo; sin él, sí", () => {
    const f = { radicadoOt: "RAD-77", fecha: "2026-12-08", sentido: "Favorable" as const, archivo: null };
    expect(erroresRespuestaDp(f, "2026-11-04", "2026-12-13", true)).toEqual([]);
    expect(erroresRespuestaDp(f, "2026-11-04", "2026-12-13")).toContain("Adjunta el PDF de la respuesta del organismo.");
  });
});

describe("búsqueda de candidatos", () => {
  it("solo se busca con 3 a 60 caracteres, sin contar los espacios de los bordes", () => {
    expect(busquedaCandidatosValida("  AB ")).toBe(false);
    expect(busquedaCandidatosValida("ABC")).toBe(true);
    expect(busquedaCandidatosValida("x".repeat(60))).toBe(true);
    expect(busquedaCandidatosValida("x".repeat(61))).toBe(false);
  });

  it("une candidatos sin repetir el mismo derecho de petición", () => {
    const c = (id: string) => ({ derechoPeticionId: id, comparendoId: "c", empresa: "E", radicadoDp: id, placa: null, numeroComparendo: "1" });
    expect(unirCandidatos([c("a")], [c("a"), c("b")]).map((x) => x.derechoPeticionId)).toEqual(["a", "b"]);
  });
});

describe("dominio del remitente (igual que AsociadorRespuesta.Dominio)", () => {
  it("saca el dominio registrable, también de «Nombre <correo>»", () => {
    expect(dominioRemitente("Sede <notificaciones@sede.medellin.gov.co>")).toBe("medellin.gov.co");
    expect(dominioRemitente("respuestas@movilidad-ejemplo.com.co")).toBe("movilidad-ejemplo.com.co");
    expect(dominioRemitente("x@Correo.Transito.ORG")).toBe("transito.org");
    expect(dominioRemitente("Secretaría de Movilidad")).toBeNull();
    expect(dominioRemitente("roto@")).toBeNull();
    expect(dominioRemitente(null)).toBeNull();
  });

  it("oficial se aprende siempre, genérico nunca, lo demás es opcional", () => {
    expect(aprendizajeDominio("medellin.gov.co")).toBe("siempre");
    expect(aprendizajeDominio("gmail.com")).toBe("no-aplica");
    expect(aprendizajeDominio("une.net.co")).toBe("no-aplica");
    expect(aprendizajeDominio(null)).toBe("no-aplica");
    expect(aprendizajeDominio("movilidad-ejemplo.com.co")).toBe("opcional");
  });
});
