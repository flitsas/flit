import { describe, expect, it } from "vitest";
import { MARCADOR_SERVICIO, MARCADOR_URL_API, construirGuia, construirGuiaServicio } from "@/lib/integracion/guia";

describe("guía por servicio habilitado", () => {
  it("indica qué enviar en dato y qué campos devuelve el servicio", () => {
    const guia = construirGuiaServicio({
      baseUrl: "https://api.ejemplo.test",
      codigo: "RUNT-VEHICULO",
      campoConsulta: "Placa",
      campos: ["Marca", "Modelo"],
    });

    expect(guia.ruta).toBe("/api/v1/external/iruc/consultas/RUNT-VEHICULO");
    expect(guia.campoConsulta).toBe("Placa");
    expect(guia.campos).toEqual(["Marca", "Modelo"]);
    expect(guia.respuestaEjemplo).toContain('"Marca": "..."');
    expect(guia.curl).toContain("VALOR_DE_PLACA");
    expect(guia.javascript).toContain("cuerpo.datos");
  });

  it("sin campos de mapeo muestra la respuesta completa del proveedor", () => {
    const guia = construirGuiaServicio({ baseUrl: "https://x.test", codigo: "S", campoConsulta: "", campos: [] });

    expect(guia.campoConsulta).toBe("dato");
    expect(guia.campos).toEqual([]);
  });
});

describe("guía de consulta por API de IRUC", () => {
  it("usa la URL del ambiente y el código del servicio en las rutas y ejemplos", () => {
    const guia = construirGuia({ baseUrl: "https://api.ejemplo.test", servicio: "CONSULTA-RUNT" });

    expect(guia.urlConfigurada).toBe(true);
    expect(guia.rutaPase).toBe("/api/v1/external/auth/token");
    expect(guia.rutaConsulta).toBe("/api/v1/external/iruc/consultas/CONSULTA-RUNT");
    expect(guia.curl).toContain('"https://api.ejemplo.test/api/v1/external/iruc/consultas/CONSULTA-RUNT"');
    expect(guia.javascript).toContain('const BASE = "https://api.ejemplo.test";');
  });

  it("muestra marcadores cuando no hay URL ni servicio, sin inventar una dirección", () => {
    const guia = construirGuia({ baseUrl: "" });

    expect(guia.urlConfigurada).toBe(false);
    expect(guia.baseUrl).toBe(MARCADOR_URL_API);
    expect(guia.servicio).toBe(MARCADOR_SERVICIO);
    expect(guia.rutaConsulta).toContain(MARCADOR_SERVICIO);
  });

  it("documenta el cuerpo con dato y las respuestas de éxito y de error", () => {
    const guia = construirGuia({ baseUrl: "https://api.ejemplo.test", servicio: "X" });

    expect(guia.cuerpoConsulta).toBe('{"dato": "ABC123"}');
    const codigos = guia.respuestas.map((r) => r.codigo);
    expect(codigos).toEqual(expect.arrayContaining(["200", "404", "409 sin_credencial", "409 cupo_agotado", "502"]));
  });

  it("nunca incluye un secreto real: solo marcadores", () => {
    const guia = construirGuia({ baseUrl: "https://api.ejemplo.test", servicio: "X" });

    expect(guia.curl).toContain("TU_SECRETO");
    expect(guia.javascript).toContain("TU_SECRETO");
    expect(guia.curl).not.toMatch(/int-[0-9a-f]{8}/);
  });
});
