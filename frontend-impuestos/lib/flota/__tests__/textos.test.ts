import { describe, expect, it } from "vitest";
import { ERRORES_FLOTA, capaYError, marcaEjecucion, textoOmision, textoResultado } from "@/lib/flota/textos";
import { CLASES_ERROR, esRelanzable, mensajeError } from "@/lib/liquidaciones/estados";

// Uso de ejemplo: capaYError({ estado: "DATOS_INCOMPLETOS", capa: "RUNT", campoFaltante: "documentNumber" })
// → { capa: "RUNT", texto: "Falta el documento del propietario en el RUNT" }. marcaEjecucion da la marca del acordeón
// («Exitosa», «Fallida», «En curso», «Omitida») y textoResultado el rótulo del resultado («Paz y salvo», «Sin obligación: …»).

const err = (codigo: string, extra: Record<string, unknown> = {}) =>
  ({ estado: "ERROR", errorCodigo: codigo, errorClase: null, errorMensaje: null, departamento: null, ...extra }) as never;

describe("C6 — textos de los códigos del contrato del scraper", () => {
  it("debt_not_liquidable: gestión directa con el departamento", () => {
    expect(mensajeError(err("debt_not_liquidable"))).toBe(
      "El portal reconoce deuda pero no la liquida en línea. Gestiónala directamente con el departamento.",
    );
  });

  it("department_unsupported: el proveedor no liquida el departamento (no el texto genérico)", () => {
    expect(mensajeError(err("department_unsupported"))).toBe("El proveedor no liquida este departamento.");
  });

  it("parse_error y auth_failed pasan a operación; solver_unavailable tiene texto propio", () => {
    expect(mensajeError(err("parse_error"))).toBe("El portal cambió y no se pudo leer. Lo resuelve operación.");
    expect(mensajeError(err("auth_failed"))).toBe("No se pudo ingresar al portal. Lo resuelve operación.");
    expect(mensajeError(err("solver_unavailable"))).toBe("El servicio de captcha no está disponible. Se reintentará; operación está avisada.");
  });

  it("parse_error (clase OPERACION) no ofrece reprocesar; GESTION_DIRECTA tampoco", () => {
    expect(esRelanzable({ estado: "ERROR", errorClase: "OPERACION", errorCodigo: "parse_error" } as never)).toBe(false);
    expect(esRelanzable({ estado: "ERROR", errorClase: "GESTION_DIRECTA", errorCodigo: "debt_not_liquidable" } as never)).toBe(false);
    expect(CLASES_ERROR.GESTION_DIRECTA).toBe("Gestión directa con el departamento");
    expect(CLASES_ERROR.OPERACION).toBe("Lo resuelve operación");
  });

  it("sin_obligacion con motivo excluido no es paz y salvo", () => {
    expect(textoResultado("sin_obligacion", "excluido")).toBe("Sin obligación: excluido del impuesto en este departamento");
    expect(textoResultado("sin_obligacion", "cancelado_o_trasladado")).toBe("Sin obligación: matrícula cancelada o trasladada");
    expect(textoResultado("paz_y_salvo")).toBe("Paz y salvo");
  });
});

describe("C4 — capa y error amigable", () => {
  it("falla de RUNT por el documento del propietario", () => {
    expect(capaYError({ estado: "DATOS_INCOMPLETOS", capa: "RUNT", errorCodigo: null, campoFaltante: "documentNumber" })).toEqual({
      capa: "RUNT",
      texto: "Falta el documento del propietario en el RUNT",
    });
  });

  it("error del portal: capa Impuestos con el texto de captcha_blocked y nunca el mensaje crudo", () => {
    const r = capaYError({ estado: "ERROR", capa: "IMPUESTO", errorCodigo: "captcha_blocked", errorMensaje: "HTTP 403 detalle técnico" });
    expect(r.capa).toBe("Impuestos");
    expect(r.texto).toBe("El portal del departamento bloqueó el ingreso. Relánzala en unos minutos.");
    expect(r.texto).not.toContain("HTTP 403");
  });

  it("el mensaje amigable del backend manda sobre el texto local", () => {
    expect(capaYError({ estado: "ERROR", capa: "IMPUESTO", errorCodigo: "timeout", mensajeAmigable: "Texto del servidor." }).texto).toBe("Texto del servidor.");
  });

  it("una ejecución exitosa no tiene capa ni error", () => {
    expect(capaYError({ estado: "EXITOSO", capa: null, errorCodigo: null })).toEqual({ capa: null, texto: null });
  });

  it("un parcial no es fallo: «Exitosa» con el aviso «Faltó descargar un recibo»", () => {
    const m = marcaEjecucion({ estado: "EXITOSO", parcial: true, resultadoStatus: "con_deuda" });
    expect(m.texto).toBe("Exitosa");
    expect(m.tono).toBe("success");
    expect(m.aviso).toBe("Faltó descargar un recibo");
  });

  it("marcas por estado: Fallida (roja), En curso (azul), Omitida (gris)", () => {
    expect(marcaEjecucion({ estado: "ERROR" })).toMatchObject({ texto: "Fallida", tono: "danger" });
    expect(marcaEjecucion({ estado: "DATOS_INCOMPLETOS" })).toMatchObject({ texto: "Fallida", tono: "danger" });
    expect(marcaEjecucion({ estado: "ENVIADO" })).toMatchObject({ texto: "En curso", tono: "info", enProceso: true });
    expect(marcaEjecucion({ estado: "OMITIDA" })).toMatchObject({ texto: "Omitida", tono: "neutral" });
  });
});

// Contrato impuestos 1.4.0 (x-flit-literales.pantalla): una ejecución OMITIDA por la regla del mismo día trae su literal en
// mensajeAmigable (flota) o errorMensaje (ítem del lote). Solo se muestran los cuatro literales conocidos; nunca otro texto.
describe("regla del mismo día — motivo de la omisión", () => {
  const PAZ = "Omitida: esta placa ya quedó en paz y salvo hoy";
  const SIN_OBLIGACION = "Omitida: esta placa ya se consultó hoy y no tiene obligación en el departamento";
  const EN_CURSO = "Omitida: ya hay una liquidación en curso de esta placa hoy";
  const LIQUIDADA = "Omitida: esta placa ya se liquidó hoy";

  it.each([PAZ, SIN_OBLIGACION, EN_CURSO, LIQUIDADA])("«%s» por mensajeAmigable o por errorMensaje", (literal) => {
    expect(textoOmision({ estado: "OMITIDA", mensajeAmigable: literal })).toBe(literal);
    expect(textoOmision({ estado: "OMITIDA", errorMensaje: literal })).toBe(literal);
    expect(capaYError({ estado: "OMITIDA", mensajeAmigable: literal })).toEqual({ capa: null, texto: literal });
  });

  it("un texto desconocido no se pinta: cae al literal de «ya se liquidó hoy»; otro estado no tiene motivo de omisión", () => {
    expect(textoOmision({ estado: "OMITIDA", errorMensaje: "texto crudo del servidor" })).toBe(LIQUIDADA);
    expect(textoOmision({ estado: "OMITIDA" })).toBe(LIQUIDADA);
    expect(textoOmision({ estado: "EXITOSO", mensajeAmigable: PAZ })).toBeNull();
  });
});

describe("literales de error de flota (x-flit-literales.errores 1.4.0)", () => {
  it("REPROCESO_TOPE, PLACA_NO_ENCONTRADA y PAGINA_TOPE con el texto del contrato", () => {
    expect(ERRORES_FLOTA.REPROCESO_TOPE).toBe("Puedes reprocesar hasta 5.000 placas por vez.");
    expect(ERRORES_FLOTA.PLACA_NO_ENCONTRADA).toBe("No encontramos esta placa en tu compañía.");
    expect(ERRORES_FLOTA.PAGINA_TOPE).toBe("pageSize admite hasta 100");
    expect(ERRORES_FLOTA.PAGINACION_INVALIDA).toBeUndefined();
  });
});
