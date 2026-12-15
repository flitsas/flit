import { describe, expect, it } from "vitest";
import { etiquetaPlantilla } from "@/components/reportes/plataforma/tipos";
import { TIPOS_AVISO } from "@/lib/avisos";
import { TIPO_COMUNICACION, TIPO_PLANTILLA, EVENTO_TIMELINE, cambioContraventor, estadoProceso, etapaSimit, nombreActor, plazoLegal, textoParaGestora, textoSemaforo, tonoSemaforo, ultimoHito } from "@/lib/etiquetas";
import { aQuery, contarFiltros, FILTROS_VACIOS, resumenPagina } from "@/lib/filtros";

describe("semáforo legal", () => {
  it("cuenta los días hábiles en tiempo y dice «Vence hoy» el último día", () => {
    expect(textoSemaforo("EnTiempo", 5)).toBe("5 días hábiles");
    expect(textoSemaforo("EnTiempo", 1)).toBe("1 día hábil");
    expect(textoSemaforo("EnTiempo", 0)).toBe("Vence hoy");
    expect(textoSemaforo("Vencido", null)).toBe("Vencido");
    expect(textoSemaforo("SinNotificar", null)).toBe("Sin notificación");
  });

  it("pinta en ámbar lo próximo a vencer y en rojo lo vencido", () => {
    expect(tonoSemaforo("EnTiempo", true)).toBe("warning");
    expect(tonoSemaforo("EnTiempo", false)).toBe("success");
    expect(tonoSemaforo("Vencido", false)).toBe("danger");
  });
});

describe("etiquetas §4.9", () => {
  it("«Último hito de notificación» nombra el DP y el aviso 4 (matriz 0.28)", () => {
    expect(ultimoHito("DpEnviado").texto).toBe("Notificado a secretaría — derecho de petición");
    expect(ultimoHito("Aviso4").texto).toBe("Notificación 4 — solicitud de cambio de contraventor");
    expect(ultimoHito("SinProcesar").tono).toBe("neutral");
  });

  it("usa los colores acordados", () => {
    expect(estadoProceso("RespuestaFavorable").tono).toBe("success");
    expect(estadoProceso("DerechoPeticion").tono).toBe("info");
    expect(cambioContraventor("RechazadoOt")).toEqual({ texto: "Rechazado OT", tono: "danger" });
  });

  it("muestra un valor desconocido tal cual, en gris", () => {
    expect(estadoProceso("Otro")).toEqual({ texto: "Otro", tono: "neutral" });
    expect(estadoProceso(null).texto).toBe("—");
  });
});

describe("filtros de la bandeja", () => {
  it("solo envía lo que tiene valor", () => {
    const q = aQuery({ ...FILTROS_VACIOS, estadoLegal: ["EnTiempo", "Vencido"], buscar: " abc ", sinGestion: true, rapido: "ProximosAVencer" });
    expect(q).toMatchObject({ estadoLegal: "EnTiempo,Vencido", buscar: "abc", sinGestion: true, rapido: "ProximosAVencer" });
    expect(q.activos).toBeUndefined();
    expect(q.nits).toBeUndefined();
  });

  it("cuenta solo lo del menú «Filtros»: ni la búsqueda, ni el estado legal, ni los atajos", () => {
    expect(contarFiltros(FILTROS_VACIOS)).toBe(0);
    expect(aQuery({ ...FILTROS_VACIOS, resultadoDp: "SinRespuesta" }).resultadoDp).toBe("SinRespuesta");
    expect(contarFiltros({ ...FILTROS_VACIOS, resultadoDp: "Favorable" })).toBe(1);
    expect(contarFiltros({ ...FILTROS_VACIOS, placas: ["X"], imposicionDesde: "2026-01-01", activos: "inactivos" })).toBe(3);
    expect(contarFiltros({ ...FILTROS_VACIOS, activos: "todos" })).toBe(0);
    expect(contarFiltros({ ...FILTROS_VACIOS, buscar: "abc", estadoLegal: ["Vencido"], rapido: "Radar" })).toBe(0);
  });

  it("resume la página del pie", () => {
    expect(resumenPagina(2, 25, 25, 300)).toBe("Mostrando 26–50 de 300");
    expect(resumenPagina(1, 25, 0, 0, "comparendos")).toBe("Sin comparendos que mostrar");
  });
});

describe("colores del contraventor (Epic GDC-4)", () => {
  it("naranja si falta asignarlo a mano, verde si lo asignó la API", async () => {
    const { consultaContraventor } = await import("@/lib/etiquetas");
    expect(consultaContraventor("NoAplica").tono).toBe("warning");
    expect(consultaContraventor("NoEncontrado").tono).toBe("warning");
    expect(consultaContraventor("Encontrado").tono).toBe("success");
  });
});

describe("textos sin tecnología para la gestora", () => {
  it("traduce los eventos guardados con los textos viejos", () => {
    expect(textoParaGestora("La API de contratos encontró el conductor.")).toBe("La consulta automática encontró el conductor.");
    expect(textoParaGestora("La consulta a la API de contratos falló: API de contratos simulada no disponible.\n{\"placa\":\"X\"}")).toBe(
      "No se pudo consultar el conductor: se reintenta más tarde o se asigna a mano.",
    );
    expect(textoParaGestora("Conductor asignado (API): JUAN, CC ****0655.")).toBe("Conductor asignado (automático): JUAN, CC ****0655.");
    expect(textoParaGestora("Aviso 1 enviado por el scheduler a x@y.co (sin descuento).")).toBe("Aviso 1 enviado automáticamente a x@y.co (sin descuento).");
    expect(textoParaGestora("Pago registrado.")).toBe("Pago registrado.");
  });

  it("los autores técnicos se leen como automáticos", () => {
    expect(nombreActor("Scheduler")).toBe("Automático");
    expect(nombreActor("API de contratos")).toBe("Consulta automática");
    expect(nombreActor("admin@empresa.local")).toBe("admin@empresa.local");
  });
});

describe("timeline: documento escaneado asociado", () => {
  it("el evento tiene etiqueta legible (la usan la fila y el filtro)", () => {
    expect(EVENTO_TIMELINE.DocumentoAsociadoOcr).toBe("Documento escaneado asociado");
  });
});

describe("etiquetas del correo de evidencia", () => {
  it("el tipo nuevo se lee en términos de negocio en comunicaciones, plantillas y línea de tiempo", () => {
    expect(TIPO_COMUNICACION.Evidencia).toBe("Documento del comparendo al conductor");
    expect(TIPO_PLANTILLA.CorreoEvidencia).toBe("Correo: documento del comparendo");
    expect(EVENTO_TIMELINE.EvidenciaEnviada).toBe("Correo con el documento registrado para envío");
    expect(EVENTO_TIMELINE.EvidenciaOmitida).toBe("Documento asociado sin correo al conductor");
    expect(etiquetaPlantilla("comparendos.evidencia")).toBe("Documento del comparendo al conductor");
  });
  it("no es un aviso: el envío manual y masivo no lo ofrece", () => {
    expect(TIPOS_AVISO.map((t) => t.valor)).not.toContain("Evidencia");
  });
});

describe("Frente 7: plazo legal de la bandeja", () => {
  const fmt = (f: string) => `<${f}>`;
  it("solo dice Caducado o Prescrito, con su fecha; en lo demás no hay nada", () => {
    expect(plazoLegal("Caducado", "2026-11-03", "2029-11-03", fmt)).toEqual({ texto: "Caducado el <2026-11-03>", tono: "danger" });
    expect(plazoLegal("Prescrito", "2026-11-03", "2029-11-03", fmt)).toEqual({ texto: "Prescrito el <2029-11-03>", tono: "info" });
    for (const e of ["SinNotificar", "EnTiempo", "Vencido"]) expect(plazoLegal(e, "2026-11-03", "2029-11-03", fmt)).toBeNull();
  });
  it("sin fecha de la fuente dice solo el estado, sin inventarla", () => {
    expect(plazoLegal("Caducado", null, null, fmt)?.texto).toBe("Caducado");
    expect(plazoLegal("Prescrito", "2026-11-03", undefined, fmt)?.texto).toBe("Prescrito");
  });
  it("la etapa en SIMIT tiene texto para las tres y guion si no aplica", () => {
    expect(etapaSimit("Multa").texto).toBe("Multa");
    expect(etapaSimit("CobroCoactivo").texto).toBe("Cobro coactivo");
    expect(etapaSimit(null).texto).toBe("—");
  });
});
