import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/lib/api";
import {
  AYUDA_VALOR_POR_CONFIRMAR,
  FRASE_DEUDA_DATO_PARCIAL,
  FRASE_VALOR_POR_CONFIRMAR,
  formatearPesos,
  fraseImpuesto,
  obtenerDetalleCelda,
  procesosFiscalesDe,
  rutaDetalleCelda,
  textoAdvertenciaImpuesto,
  textoMetaProcesoFiscal,
  textoMotivoNa,
  textoTipoError,
  traducirErrorDetalle,
  valorPorConfirmar,
  documentosPortalDe,
  etiquetaDocumentoPortal,
  tieneConstanciaConsulta,
  type ResultadoImpuestoDetalle,
} from "@/lib/tablero/detalle";
import { simitVehiculo } from "./datosDetalle";

// Uso de ejemplo: const detalle = await obtenerDetalleCelda(loteId, vehiculoId, "SIMIT_VEHICULO", signal);
// si falla, traducirErrorDetalle(error) dice si no está disponible (404), si falta permiso (403) o el mensaje de la API.

afterEach(() => vi.unstubAllGlobals());

const espacios = (texto: string) => texto.replace(/\s/g, " ");

describe("detalle — URL por vehículo y fuente", () => {
  it("arma /diagnosticos/{id}/vehiculos/{vid}/consultas/{fuente}", () => {
    expect(rutaDetalleCelda("lote-1", "vehiculo-2", "SIMIT_VEHICULO")).toBe("/diagnosticos/lote-1/vehiculos/vehiculo-2/consultas/SIMIT_VEHICULO");
  });

  it("codifica los segmentos de la ruta", () => {
    expect(rutaDetalleCelda("a/b", "c d", "RUNT")).toBe("/diagnosticos/a%2Fb/vehiculos/c%20d/consultas/RUNT");
  });

  it("obtenerDetalleCelda hace GET por el BFF y devuelve el detalle tal cual", async () => {
    const cuerpo = simitVehiculo();
    const fetchMock = vi.fn(async () => Response.json(cuerpo));
    vi.stubGlobal("fetch", fetchMock);
    await expect(obtenerDetalleCelda("lote-1", "vehiculo-2", "SIMIT_VEHICULO")).resolves.toEqual(cuerpo);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe("/api/v1/diagnostico/diagnosticos/lote-1/vehiculos/vehiculo-2/consultas/SIMIT_VEHICULO");
    expect(init.method).toBe("GET");
  });

  it("HU #14562 (seguridad M2, D19): la lectura del detalle no queda en la caché del navegador (cache: no-store)", async () => {
    const fetchMock = vi.fn(async () => Response.json(simitVehiculo()));
    vi.stubGlobal("fetch", fetchMock);
    await obtenerDetalleCelda("lote-1", "vehiculo-2", "SIMIT_VEHICULO");
    const [, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(init.cache).toBe("no-store");
  });
});

describe("detalle — traduce 403 y 404", () => {
  it("404 NO_ENCONTRADO: el detalle no está disponible", () => {
    const e = traducirErrorDetalle(new ApiError(404, "No existe", "NO_ENCONTRADO"));
    expect(e.tipo).toBe("NO_DISPONIBLE");
    expect(e.titulo).toMatch(/no está disponible/i);
  });

  it("403: sin permiso, con o sin código", () => {
    expect(traducirErrorDetalle(new ApiError(403, "x")).tipo).toBe("SIN_PERMISO");
    const e = traducirErrorDetalle(new ApiError(403, "x", "SIN_EMPRESA"));
    expect(e.tipo).toBe("SIN_PERMISO");
    expect(e.titulo).toMatch(/permiso/i);
  });

  it("otro error: FALLO con el mensaje de la API", () => {
    const e = traducirErrorDetalle(new ApiError(500, "Diagnóstico no respondió. Intenta de nuevo en un momento."));
    expect(e).toEqual({ tipo: "FALLO", titulo: "No se pudo cargar el detalle", mensaje: "Diagnóstico no respondió. Intenta de nuevo en un momento." });
  });

  it("un error que no es de la API no rompe la traducción", () => {
    expect(traducirErrorDetalle("raro").tipo).toBe("FALLO");
  });
});

describe("detalle — textos de error, N/A y pesos", () => {
  it.each([
    ["TIMEOUT", /no respondió a tiempo/i],
    ["RED", /conexión/i],
    ["PERSONAS_CON_ERROR", /personas no se pudieron consultar/i],
    ["BLOQUEADA_POR_RUNT", /RUNT del vehículo/i],
    ["SIN_PLACA", /no tiene placa/i],
    ["SIN_IDENTIFICADOR", /ni placa ni VIN/i],
    ["NO_CONECTADO", /no está conectada/i],
    ["NO_CONFIRMADO", /no quedó confirmado/i],
    ["MODELO_NO_ACEPTADO", /modelo/i],
    ["DOCUMENTO_NO_COINCIDE", /no coincide/i],
    ["DOCUMENTO_NO_HOMOLOGADO", /no está homologado/i],
    ["VEHICULO_NO_ENCONTRADO", /no aparece/i],
    ["VEHICULO_NO_CONSULTABLE", /no se puede consultar/i],
    ["VEHICULO_NO_REGISTRADO", /RUNT no registra/i],
    ["REQUIERE_ACTUALIZACION", /actualizar/i],
    ["SIN_DOCUMENTO", /documento del propietario/i],
    ["SIN_MODELO", /modelo del vehículo/i],
    ["ORGANISMO_INCOMPLETO", /municipio/i],
    ["SIN_NOMBRE_PROPIETARIO", /nombre del propietario/i],
  ])("%s se traduce", (codigo, texto) => {
    expect(textoTipoError(codigo)).toMatch(texto);
  });

  it.each([
    ["AUTENTICACION", "El proveedor rechazó las credenciales de FLIT. Avísale al administrador para que las renueve; luego puedes reprocesar la consulta."],
    ["LIMITE_PROVEEDOR", "El proveedor limitó las consultas por ahora. Se reintentará automáticamente."],
    ["FUENTE_INACTIVA", "El portal del departamento está temporalmente deshabilitado. Se reintentó automáticamente sin éxito; intenta de nuevo más tarde."],
  ])("%s (fallo del proveedor) tiene su texto exacto", (codigo, texto) => {
    expect(textoTipoError(codigo)).toBe(texto);
  });

  it("un código desconocido o nulo da un texto genérico, sin mostrar el código crudo", () => {
    expect(textoTipoError("ALGO_NUEVO")).toBe("La fuente respondió con un error.");
    expect(textoTipoError(null)).toBe("La fuente respondió con un error.");
  });

  it("motivos de N/A", () => {
    expect(textoMotivoNa("SERVICIO_PUBLICO")).toMatch(/servicio público/i);
    expect(textoMotivoNa("DEPARTAMENTO_NO_SOPORTADO")).toBe(
      "La liquidación del impuesto aún no está disponible para el departamento donde está matriculado el vehículo.",
    );
    expect(textoMotivoNa("SIN_DOCUMENTO_LOCATARIO")).toMatch(/locatario/i);
    expect(textoMotivoNa(null)).toBe("Esta consulta no aplica a este vehículo.");
    // Contrato 1.9.0 (HU #14959): regla del mismo día del impuesto.
    expect(textoMotivoNa("YA_LIQUIDADA_HOY")).toBe("Ya consultado hoy: paz y salvo");
    expect(textoMotivoNa("EN_CURSO_HOY")).toBe("Consulta de impuesto en curso hoy");
  });

  it("pesos sin decimales a partir de texto o número; vacío como guion", () => {
    expect(espacios(formatearPesos("500000"))).toBe("$ 500.000");
    expect(espacios(formatearPesos(45000000))).toBe("$ 45.000.000");
    expect(formatearPesos(null)).toBe("—");
    expect(formatearPesos("no-numero")).toBe("—");
  });
});

// Uso de ejemplo (ola impuesto-fuente-real, diseno.md §5.2): fraseImpuesto(resultado) dice «Con deuda (dato parcial)…» si la
// fuente no leyó todas las vigencias; textoAdvertenciaImpuesto(advertencia) nombra el campo que no coincide, nunca su valor.
describe("detalle — impuesto contra la fuente real: dato parcial, advertencias y errores nuevos", () => {
  it("deuda con dato parcial: la frase lo dice aunque traiga monto", () => {
    expect(fraseImpuesto({ tiene_deuda: true, monto_total: 350000, dato_parcial: true, vigencias: [] })).toBe(FRASE_DEUDA_DATO_PARCIAL);
    expect(FRASE_DEUDA_DATO_PARCIAL).toBe("Con deuda (dato parcial): la fuente no leyó todas las vigencias.");
  });

  it("sin dato parcial, las frases de siempre", () => {
    expect(fraseImpuesto({ tiene_deuda: true, monto_total: null, vigencias: [] })).toBe("Deuda sin valor informado");
    expect(fraseImpuesto({ tiene_deuda: false, monto_total: 0, vigencias: [] })).toBe("Sin deuda");
    expect(fraseImpuesto({ tiene_deuda: true, monto_total: 350000, dato_parcial: false, vigencias: [] })).toBeNull();
  });

  it("al día con dato parcial: la fuente no entregó el documento completo", () => {
    expect(fraseImpuesto({ tiene_deuda: false, monto_total: 0, dato_parcial: true, vigencias: [] })).toBe(
      "Al día (dato parcial): la fuente no entregó el documento completo.",
    );
  });

  it.each([
    ["vehicleType", "La clase del vehículo no coincide con la del portal del impuesto."],
    ["secretaryCity", "La ciudad del organismo no coincide con la del portal del impuesto."],
    ["vehicleServiceType", "El tipo de servicio del vehículo no coincide con el del portal del impuesto."],
    ["vehicleFuelType", "El combustible del vehículo no coincide con el del portal del impuesto."],
    ["vehicleBrand", "La marca del vehículo no coincide con la del portal del impuesto."],
    ["vehicleModel", "El modelo del vehículo no coincide con el del portal del impuesto."],
    ["OwnerName", "El nombre del propietario no coincide con el del portal del impuesto."],
    ["DocumentNumber", "El documento del propietario no coincide con el del portal del impuesto."],
    ["campoNuevoDelProveedor", "Un dato enviado no coincide con el del portal del impuesto."],
    ["otro", "Un dato enviado no coincide con el del portal del impuesto."],
    ["", "Un dato enviado no coincide con el del portal del impuesto."],
  ])("validación de %s: dice qué no coincide, sin el valor", (campo, texto) => {
    expect(textoAdvertenciaImpuesto({ tipo: "VALIDACION", campo, anio: null, texto: "valor enviado X / portal Y" })).toBe(texto);
  });

  it("aviso: el código conocido en claro; si no se reconoce, la vigencia, y nunca el texto del servidor", () => {
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "", anio: null, codigo: "clearance_unavailable", texto: "mensaje crudo del portal" })).toBe(
      "El portal no entregó el documento de paz y salvo.",
    );
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "", anio: null, codigo: "pdf_download_failed", texto: "mensaje crudo" })).toBe(
      "El portal no entregó el PDF de la liquidación.",
    );
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "", anio: 2024, codigo: "period_not_liquidable", texto: "mensaje crudo" })).toBe(
      "Hay una vigencia pendiente, pero el portal no permite liquidarla (2024).",
    );
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "OwnerName", anio: null, codigo: "payload_mismatch", texto: "El dato OwnerName enviado no coincide" })).toBe(
      "El nombre del propietario no coincide con el del portal del impuesto.",
    );
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "", anio: 2025, texto: "algo del portal" })).toBe(
      "El portal del impuesto informó un aviso sobre la vigencia 2025.",
    );
    expect(textoAdvertenciaImpuesto({ tipo: "AVISO", campo: "", anio: null, texto: "algo del portal" })).toBe("El portal del impuesto informó un aviso.");
  });

  it("tipo_error nuevos de la fuente real tienen su texto exacto", () => {
    expect(textoTipoError("CREDENCIAL_NO_CONFIGURADA")).toBe("Credencial de impuesto no configurada para la compañía.");
    expect(textoTipoError("NO_CONFIRMADO_TIEMPO")).toBe(
      "El portal del departamento tardó demasiado en responder. Se reintentó automáticamente sin éxito.",
    );
  });

  it.each([
    ["PROPIETARIO_NO_COINCIDE", "Los datos del propietario no coinciden con los del portal del departamento. Revisa el documento del propietario."],
    ["PORTAL_RECHAZO", "El portal del departamento rechazó la consulta de esta placa."],
    ["PORTAL_FALLO", "El portal del departamento falló al responder. Puedes relanzar la placa."],
    ["PORTAL_CAMBIO", "El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico."],
    ["PORTAL_TIEMPO", "El portal del departamento tardó demasiado en responder. Puedes relanzar la placa."],
    ["PORTAL_ACCESO", "No se pudo ingresar al portal. Lo resuelve operación."],
    ["PLACA_NO_INSCRITA", "La placa no se encuentra inscrita en el portal del departamento o no tiene vigencias pendientes."],
    ["CAPTCHA_BLOQUEADO", "El portal del departamento bloqueó el ingreso. Se reintentó automáticamente sin éxito."],
    ["SOLICITUD_INVALIDA", "Los datos enviados para esta placa no son válidos. Revisa el contacto de impuesto del departamento: el portal exige correo, teléfono o dirección y alguno no llegó."],
    ["NO_CONFIRMADO_TIEMPO", "El portal del departamento tardó demasiado en responder. Se reintentó automáticamente sin éxito."],
    ["FUENTE_INACTIVA", "El portal del departamento está temporalmente deshabilitado. Se reintentó automáticamente sin éxito; intenta de nuevo más tarde."],
  ])("%s (error del portal del impuesto) tiene su texto exacto", (codigo, texto) => {
    expect(textoTipoError(codigo)).toBe(texto);
  });

  it.each([
    ["NO_CONFIRMADO", "El impuesto no quedó confirmado."],
    ["ESTADO_NO_OK", "La fuente rechazó la consulta."],
  ])("%s conserva su texto", (codigo, texto) => {
    expect(textoTipoError(codigo)).toBe(texto);
  });
});

// Uso de ejemplo: procesosFiscalesDe(vigencia) → [] si la respuesta vieja no trae `procesos_fiscales`; valorPorConfirmar(v) →
// true solo con `valor_por_confirmar: true`; textoMetaProcesoFiscal(p) → «Estado: X · Resolución: Y · Código: Z» con lo que exista.
describe("detalle — impuesto: procesos fiscales y valor por confirmar (contrato 1.11.0)", () => {
  const base = { anio: 2024, valor: 0, pagada: false };

  it("respuesta vieja sin los campos nuevos: sin procesos y el valor no queda por confirmar", () => {
    expect(procesosFiscalesDe(base)).toEqual([]);
    expect(valorPorConfirmar(base)).toBe(false);
  });

  it("valor_por_confirmar true lo marca; false o null no", () => {
    expect(valorPorConfirmar({ ...base, valor_por_confirmar: true })).toBe(true);
    expect(valorPorConfirmar({ ...base, valor_por_confirmar: false })).toBe(false);
    expect(valorPorConfirmar({ ...base, valor_por_confirmar: null as never })).toBe(false);
  });

  it("procesos: conserva los campos y lleva a null lo que no es texto; un procesos_fiscales que no es arreglo da []", () => {
    const procesos = [
      { codigo: "C-1", descripcion: "Cobro coactivo", estado: "ACTIVO", resolucion: "R-77" },
      { codigo: 12 as never, descripcion: null, estado: undefined as never, resolucion: "R-9" },
      null as never,
    ];
    expect(procesosFiscalesDe({ ...base, procesos_fiscales: procesos })).toEqual([
      { codigo: "C-1", descripcion: "Cobro coactivo", estado: "ACTIVO", resolucion: "R-77" },
      { codigo: null, descripcion: null, estado: null, resolucion: "R-9" },
    ]);
    expect(procesosFiscalesDe({ ...base, procesos_fiscales: null as never })).toEqual([]);
    expect(procesosFiscalesDe({ ...base, procesos_fiscales: "x" as never })).toEqual([]);
  });

  it("meta del proceso: solo lo que existe, en orden estado · resolución · código", () => {
    expect(textoMetaProcesoFiscal({ codigo: "C-1", descripcion: "d", estado: "ACTIVO", resolucion: "R-77" })).toBe(
      "Estado: ACTIVO · Resolución: R-77 · Código: C-1",
    );
    expect(textoMetaProcesoFiscal({ codigo: null, descripcion: "d", estado: " ", resolucion: "R-77" })).toBe("Resolución: R-77");
    expect(textoMetaProcesoFiscal({ codigo: null, descripcion: "d", estado: null, resolucion: null })).toBe("");
  });

  it("literales de «Por confirmar»", () => {
    expect(FRASE_VALOR_POR_CONFIRMAR).toBe("Por confirmar");
    expect(AYUDA_VALOR_POR_CONFIRMAR).toBe("El portal no informa el monto; confírmalo con la entidad");
  });
});

// Uso de ejemplo: documentosPortalDe(resultado) → [] si el detalle viejo no trae `documentos_portal`; cada documento conserva su
// `posicion` (1-based, en el orden recibido) porque la descarga es «documento-<posicion>». tieneConstanciaConsulta(r) → false si
// falta el campo. etiquetaDocumentoPortal(d) → «Historial de pagos», «Estado de cuenta» o «Notificación <año>».
describe("detalle — impuesto: documentos del portal y constancia de consulta (contrato 1.13.0)", () => {
  const base: ResultadoImpuestoDetalle = { tiene_deuda: false, vigencias: [] };
  const doc = (cambios: Record<string, unknown> = {}) => ({
    tipo: "HISTORIAL_PAGOS",
    anio: null,
    numero: null,
    fecha: null,
    descripcion: null,
    tiene_archivo: true,
    ...cambios,
  });

  it("detalle viejo sin los campos: sin documentos y sin constancia", () => {
    expect(documentosPortalDe(base)).toEqual([]);
    expect(tieneConstanciaConsulta(base)).toBe(false);
  });

  it("constancia: solo con tiene_constancia_consulta true", () => {
    expect(tieneConstanciaConsulta({ ...base, tiene_constancia_consulta: true })).toBe(true);
    expect(tieneConstanciaConsulta({ ...base, tiene_constancia_consulta: false })).toBe(false);
    expect(tieneConstanciaConsulta({ ...base, tiene_constancia_consulta: "true" as never })).toBe(false);
  });

  it("documentos: conserva el orden y la posición recibida; descarta tipos desconocidos sin correr la posición", () => {
    const documentos = [
      doc({ numero: "H-1", fecha: "2026-11-30" }),
      doc({ tipo: "OTRO" }),
      doc({ tipo: "NOTIFICACION", anio: 2024, tiene_archivo: false, numero: 7 as never }),
      null,
    ];
    expect(documentosPortalDe({ ...base, documentos_portal: documentos as never })).toEqual([
      { posicion: 1, tipo: "HISTORIAL_PAGOS", anio: null, numero: "H-1", fecha: "2026-11-30", descripcion: null, tiene_archivo: true },
      { posicion: 3, tipo: "NOTIFICACION", anio: 2024, numero: null, fecha: null, descripcion: null, tiene_archivo: false },
    ]);
    expect(documentosPortalDe({ ...base, documentos_portal: null as never })).toEqual([]);
    expect(documentosPortalDe({ ...base, documentos_portal: "x" as never })).toEqual([]);
  });

  it("documentos más allá de la posición 20 no se pueden pedir: quedan sin archivo", () => {
    const documentos = Array.from({ length: 21 }, () => doc());
    const leidos = documentosPortalDe({ ...base, documentos_portal: documentos as never });
    expect(leidos[19].tiene_archivo).toBe(true);
    expect(leidos[20]).toMatchObject({ posicion: 21, tiene_archivo: false });
  });

  it("etiquetas: historial, estado de cuenta y notificación con su año si viene", () => {
    expect(etiquetaDocumentoPortal({ tipo: "HISTORIAL_PAGOS", anio: null })).toBe("Historial de pagos");
    expect(etiquetaDocumentoPortal({ tipo: "ESTADO_CUENTA", anio: 2025 })).toBe("Estado de cuenta");
    expect(etiquetaDocumentoPortal({ tipo: "NOTIFICACION", anio: 2024 })).toBe("Notificación 2024");
    expect(etiquetaDocumentoPortal({ tipo: "NOTIFICACION", anio: null })).toBe("Notificación");
  });
});
