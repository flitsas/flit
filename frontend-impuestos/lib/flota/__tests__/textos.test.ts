import { describe, expect, it } from "vitest";
import {
  ERRORES_FLOTA,
  INDICADORES,
  PROCESOS_FISCALES_VISIBLES,
  TEXTOS_VIGENCIA,
  TEXTO_ULTIMA_FALLIDA,
  VER_PARTICULARES,
  capaYError,
  chipSituacion,
  detalleProcesoFiscal,
  marcaEjecucion,
  nombreDepartamento,
  notaConDeuda,
  notaSinObligacion,
  textoOmision,
  textoResultado,
  textoServicioPublico,
  verMasProcesos,
} from "@/lib/flota/textos";
import { formatoMonto } from "@/lib/liquidaciones/formato";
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
    expect(mensajeError(err("parse_error"))).toBe(
      "El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico.",
    );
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

// Situación por placa (impuestos.v1 1.6.0): chip de la grilla, notas de los indicadores y nombre del departamento en
// formato título. Uso de ejemplo: chipSituacion("CON_DEUDA", 884000) → { texto: "Debe $ 884.000", tono: "warning" }.
describe("situación de la placa — chip de la grilla", () => {
  const monto = (v: number) => formatoMonto(v);
  it.each([
    ["CON_DEUDA", 884000, `Debe ${monto(884000)}`, "warning"],
    ["CON_DEUDA", null, "Debe · valor por confirmar", "warning"],
    ["COACTIVO", null, "Cobro coactivo", "danger"],
    ["COACTIVO", 120000, `Cobro coactivo · ${monto(120000)}`, "danger"],
    ["AL_DIA", null, "Al día", "success"],
    ["SIN_OBLIGACION", null, "Sin obligación en el departamento", "neutral"],
    ["NO_APLICA", null, "Servicio público: no aplica", "neutral"],
    ["SIN_COBERTURA", null, "Departamento sin consulta automática", "neutral"],
    ["EN_CURSO", null, "Consultando", "info"],
    ["SIN_INFORMACION", null, "Sin información", "neutral"],
  ] as const)("%s (total %s) → «%s»", (situacion, total, texto, tono) => {
    expect(chipSituacion(situacion, total)).toEqual({ texto, tono });
  });

  it("backend viejo (sin situación) o valor desconocido: sin chip", () => {
    expect(chipSituacion(undefined, null)).toBeNull();
    expect(chipSituacion(null, 100)).toBeNull();
    expect(chipSituacion("OTRA_COSA", 100)).toBeNull();
  });

  it("última ejecución fallida: nota fija", () => {
    expect(TEXTO_ULTIMA_FALLIDA).toBe("No se pudo actualizar la última vez");
  });
});

describe("indicadores de situación — notas", () => {
  it("con deuda: monto por pagar y placas sin valor; ninguna si no hay placas", () => {
    expect(notaConDeuda({ placas: 174, total: 346149333, sinValor: 121 })).toBe(`${formatoMonto(346149333)} por pagar; 121 sin valor confirmado`);
    expect(notaConDeuda({ placas: 3, total: 1000, sinValor: 0 })).toBe(`${formatoMonto(1000)} por pagar`);
    expect(notaConDeuda({ placas: 0, total: 0, sinValor: 0 })).toBe("Ninguna placa debe");
    expect(notaConDeuda({ placas: 2, total: null, sinValor: 2 })).toBe("2 sin valor confirmado");
  });

  it("con deuda y total 0 (ninguna con valor): sin «$ 0 por pagar», solo las placas sin valor confirmado", () => {
    expect(notaConDeuda({ placas: 5, total: 0, sinValor: 5 })).toBe("5 sin valor confirmado");
    expect(notaConDeuda({ placas: 1, total: 0, sinValor: 1 })).toBe("1 sin valor confirmado");
    expect(notaConDeuda({ placas: 4, total: 2500, sinValor: 1 })).toBe(`${formatoMonto(2500)} por pagar; 1 sin valor confirmado`);
  });

  it("servicio público y sin obligación, en singular y plural con separador de miles", () => {
    expect(textoServicioPublico(1117)).toBe("1.117 vehículos de servicio público: no pagan este impuesto");
    expect(textoServicioPublico(1)).toBe("1 vehículo de servicio público: no paga este impuesto");
    expect(VER_PARTICULARES).toBe("Ver los particulares");
    expect(notaSinObligacion(3)).toBe("Además, 3 placas sin obligación en el departamento");
    expect(notaSinObligacion(1)).toBe("Además, 1 placa sin obligación en el departamento");
  });

  it("vigencias: «Proceso fiscal», «Ninguno», «Por confirmar», «Sin descripción» y «Ver menos»", () => {
    expect(TEXTOS_VIGENCIA).toEqual({
      procesoFiscal: "Proceso fiscal",
      ninguno: "Ninguno",
      porConfirmar: "Por confirmar",
      sinDescripcion: "Sin descripción",
      verMenos: "Ver menos",
    });
  });

  // impuestos.v1 1.6.0: procesosFiscales por vigencia (contrato del webhook §4.2.1).
  it("detalle de un proceso fiscal: solo lo que exista, en orden Estado · Resolución · Código", () => {
    expect(detalleProcesoFiscal({ codigo: "PF-1", descripcion: "Cobro coactivo", estado: "Abierto", resolucion: "R-77" })).toBe("Estado: Abierto · Resolución: R-77 · Código: PF-1");
    expect(detalleProcesoFiscal({ codigo: null, descripcion: "Cobro coactivo", estado: "Abierto", resolucion: null })).toBe("Estado: Abierto");
    expect(detalleProcesoFiscal({ codigo: "PF-1", descripcion: null, estado: "  ", resolucion: null })).toBe("Código: PF-1");
    expect(detalleProcesoFiscal({ codigo: null, descripcion: "Cobro coactivo", estado: null, resolucion: null })).toBeNull();
  });

  it("«Ver N más» y tope de 3 procesos visibles", () => {
    expect(verMasProcesos(2)).toBe("Ver 2 más");
    expect(verMasProcesos(14)).toBe("Ver 14 más");
    expect(PROCESOS_FISCALES_VISIBLES).toBe(3);
  });

  it("nota de «En cobro coactivo»: proceso fiscal o de cobro coactivo abierto", () => {
    expect(INDICADORES.coactivo).toBe("En cobro coactivo");
    expect(INDICADORES.notaCoactivo).toBe("Con proceso fiscal o de cobro coactivo abierto");
  });
});

describe("nombreDepartamento — formato título con tildes", () => {
  it.each([
    ["CUNDINAMARCA", "Cundinamarca"],
    ["BOGOTA D.C.", "Bogotá D.C."],
    ["BOGOTÁ, D.C.", "Bogotá, D.C."],
    ["NORTE DE SANTANDER", "Norte de Santander"],
    ["VALLE DEL CAUCA", "Valle del Cauca"],
    ["ATLANTICO", "Atlántico"],
    ["BOLIVAR", "Bolívar"],
    ["BOYACA", "Boyacá"],
    ["CAQUETA", "Caquetá"],
    ["CHOCO", "Chocó"],
    ["CORDOBA", "Córdoba"],
    ["GUAINIA", "Guainía"],
    ["NARIÑO", "Nariño"],
    ["NARINO", "Nariño"],
    ["QUINDIO", "Quindío"],
    ["VAUPES", "Vaupés"],
    ["LA GUAJIRA", "La Guajira"],
    ["ARCHIPIELAGO DE SAN ANDRES, PROVIDENCIA Y SANTA CATALINA", "Archipiélago de San Andrés, Providencia y Santa Catalina"],
    ["Antioquia", "Antioquia"],
  ])("«%s» → «%s»", (entrada, salida) => {
    expect(nombreDepartamento(entrada)).toBe(salida);
  });

  it("vacío o espacios: cadena vacía, sin lanzar", () => {
    expect(nombreDepartamento("")).toBe("");
    expect(nombreDepartamento("   ")).toBe("");
  });
});
