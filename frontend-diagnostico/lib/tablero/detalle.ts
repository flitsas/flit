// Detalle de una celda del tablero (HU #13801, F06-H4). Tipos del contrato de HU #13798 (operationId obtenerDetalleCelda
// en contracts/openapi/diagnostico.v1.yaml): GET /diagnosticos/{id}/vehiculos/{vid}/consultas/{fuente}, en snake_case.
// El DTO es cerrado fuera de `resultado` y `respuesta_fuente`: nunca trae origen ni usuario manual (R-20), así que la vista de
// la compañía no tiene con qué distinguir una celda llenada a mano (Q5). `respuesta_fuente` (HU #14087 AC8 ajustado) trae TODO
// lo que respondió la fuente, incluidos datos personales, por decisión del usuario; la página del detalle solo pinta los datos
// de la consulta, en español (lib/tablero/etiquetasRespuesta). El detalle trae además `identificador` y `nombre_diagnostico`
// para que la página en pestaña nueva se titule sola (HU #14087).
import { ApiError, apiFetch } from "@/lib/api";
import { FUENTES, type Fuente } from "@/lib/configuracion";
import type { EstadoCelda, MotivoNa } from "@/lib/tablero/api";

export interface PropietarioRunt {
  tipo_documento: string | null;
  tipo_propiedad: string | null;
}

export interface ResultadoRuntDetalle {
  placa: string | null;
  vin: string | null;
  servicio: string | null;
  clase: string | null;
  organismo: string | null;
  propietarios: PropietarioRunt[];
  locatarios: number;
}

export interface Comparendo {
  numero: string | null;
  fecha: string | null;
  /** Texto decimal en pesos. */
  valor: string | null;
  estado: string | null;
  organismo: string | null;
}

export interface ResultadoSimitDetalle {
  semaforo: "VERDE" | "AMARILLO" | "ROJO" | null;
  /** Total de comparendos, aunque la lista venga cortada. */
  cantidad_comparendos: number;
  /** Como mucho 100. */
  comparendos: Comparendo[];
  comparendos_truncados: boolean;
  /** HU #14563 B4: los campos tipados se omiten (o llegan null) si la fuente no los informó; nunca se infieren. */
  total_general?: string | null;
  total_por_pagar?: string | null;
  paz_y_salvo?: boolean | null;
  suspendida?: boolean | null;
  cancelada?: boolean | null;
  multas?: MultaSimit[] | null;
  acuerdos_pago?: AcuerdoPagoSimit[] | null;
  resoluciones?: ResolucionSimit[] | null;
  cantidad_resoluciones?: number | null;
}

/** HU #14563 B4. Infracción de una multa; `descripcion` null si la fuente no la trae. */
export interface InfraccionSimit {
  codigo?: string | null;
  descripcion?: string | null;
}

/** HU #14563 B4. Multa del SIMIT, sin el infractor. */
export interface MultaSimit {
  numero?: string | null;
  fecha?: string | null;
  valor?: string | null;
  valor_pagar?: string | null;
  estado_cartera?: string | null;
  organismo?: string | null;
  codigos?: string | null;
  infracciones?: InfraccionSimit[] | null;
}

/** HU #14563 B4. Acuerdo de pago del SIMIT. */
export interface AcuerdoPagoSimit {
  estado?: string | null;
  cuotas_abonadas?: string | null;
  cuotas_pendientes?: string | null;
  pendiente?: string | null;
  fecha?: string | null;
  organismo?: string | null;
}

/** HU #14563 B4. Resolución del SIMIT. */
export interface ResolucionSimit {
  numero?: string | null;
  fecha?: string | null;
  estado?: string | null;
  valor?: string | null;
  organismo?: string | null;
}

/** HU #14563 B5. Un intento no manual de la consulta. `tipo_error` (D15) es opcional: etiqueta de negocio. */
export interface IntentoConsultaCliente {
  n: number;
  inicio: string;
  fin: string;
  duracion_ms: number;
  resultado: "EXITOSO" | "ERROR";
  disparador: "AUTOMATICO" | "REPROCESO";
  desde_cache: boolean;
  tipo_error?: string | null;
}

/** HU #14563 B5. Auditoría de la consulta visible a la compañía. */
export interface AuditoriaConsulta {
  inicio: string;
  fin: string;
  duracion_ms: number;
  intentos: number;
  intentos_detalle: IntentoConsultaCliente[];
}

export const FRASE_SIN_PAZ_Y_SALVO_INFORMADO = "La fuente no informó paz y salvo";
export const FRASE_SIN_VALOR_INFORMADO = "Sin valor informado";
export const FRASE_SIN_RESOLUCIONES_INFORMADAS = "La fuente no informó resoluciones";

/** Texto del paz y salvo: solo lo que afirma la fuente; nunca se deduce de cero comparendos (R4). */
export function textoPazYSalvo(valor: boolean | null | undefined): string {
  if (valor === true) return "Está a paz y salvo";
  if (valor === false) return "No está a paz y salvo";
  return FRASE_SIN_PAZ_Y_SALVO_INFORMADO;
}

/** Total adeudado: `total_por_pagar` y, si falta, `total_general`. Ausente → «Sin valor informado», nunca «$ 0». */
export function textoTotalSimit(r: ResultadoSimitDetalle): string {
  const valor = r.total_por_pagar ?? r.total_general ?? null;
  return valor === null || valor === "" ? FRASE_SIN_VALOR_INFORMADO : formatearPesos(valor);
}

/** Infracción «código · descripción»; sin descripción, solo el código. */
export function textoInfraccion(i: InfraccionSimit): string {
  const codigo = i.codigo ?? "";
  return i.descripcion ? (codigo ? `${codigo} · ${i.descripcion}` : i.descripcion) : codigo || "—";
}

/** Duración legible de la auditoría: «850 ms» o «4,2 s». */
export function textoDuracion(ms: number): string {
  if (ms < 1000) return `${ms} ms`;
  return `${(ms / 1000).toLocaleString("es-CO", { maximumFractionDigits: 1 })} s`;
}

export interface FuenteAvaluo {
  fuente: string | null;
  estado: "OK" | "SIN_DATOS" | "ERROR" | null;
  valor: number | null;
  muestras: number | null;
  fecha: string | null;
}

export interface ResultadoAvaluoDetalle {
  sin_valor_comercial: boolean;
  valor_sugerido: number | null;
  fuente_principal: "fasecolda" | "mercado_libre" | "base_gravable" | null;
  fuentes: FuenteAvaluo[];
}

/** Vigencia del impuesto departamental (HU #13864, Q1 = a): año, valor en pesos enteros y si está pagada. */
export interface VigenciaImpuestoDetalle {
  anio: number;
  valor: number;
  pagada: boolean;
  /** Fuente real (contrato-api.md B1): se omiten si la fuente no los informó. */
  referencia_pago?: string | null;
  /** «AAAA-MM-DD». */
  fecha_vencimiento?: string | null;
  /** Hay PDF de liquidación de esta vigencia; se baja por vehículo + año, nunca por id de archivo. */
  tiene_liquidacion?: boolean;
  /** Procesos fiscales o de cobro coactivo de la vigencia (contrato 1.11.0). Respuestas viejas no lo traen: leer con `procesosFiscalesDe`. */
  procesos_fiscales?: ProcesoFiscalImpuesto[];
  /** El portal no informó el monto: `valor` llega en 0 pero no es cero (contrato 1.11.0). Leer con `valorPorConfirmar`. */
  valor_por_confirmar?: boolean;
}

/** Proceso fiscal o de cobro coactivo de una vigencia. Texto del portal: se pinta como texto, nunca como HTML. */
export interface ProcesoFiscalImpuesto {
  codigo: string | null;
  descripcion: string | null;
  estado: string | null;
  resolucion: string | null;
}

export const FRASE_VALOR_POR_CONFIRMAR = "Por confirmar";
export const AYUDA_VALOR_POR_CONFIRMAR = "El portal no informa el monto; confírmalo con la entidad";

const textoONulo = (valor: unknown): string | null => (typeof valor === "string" ? valor : null);

/** Procesos fiscales de la vigencia, leídos a la defensiva: ausente o no arreglo ⇒ []; un campo que no es texto ⇒ null. */
export function procesosFiscalesDe(vigencia: VigenciaImpuestoDetalle): ProcesoFiscalImpuesto[] {
  const procesos: unknown = vigencia.procesos_fiscales;
  if (!Array.isArray(procesos)) return [];
  return procesos
    .filter((p): p is Record<string, unknown> => typeof p === "object" && p !== null)
    .map((p) => ({
      codigo: textoONulo(p.codigo),
      descripcion: textoONulo(p.descripcion),
      estado: textoONulo(p.estado),
      resolucion: textoONulo(p.resolucion),
    }));
}

/** El monto de la vigencia está por confirmar (ausente ⇒ false). */
export function valorPorConfirmar(vigencia: VigenciaImpuestoDetalle): boolean {
  return vigencia.valor_por_confirmar === true;
}

/** «Estado: X · Resolución: Y · Código: Z» con solo los datos que existan; vacío si ninguno. */
export function textoMetaProcesoFiscal(proceso: ProcesoFiscalImpuesto): string {
  const partes: [string, string | null][] = [
    ["Estado", proceso.estado],
    ["Resolución", proceso.resolucion],
    ["Código", proceso.codigo],
  ];
  return partes
    .filter(([, valor]) => valor !== null && valor.trim() !== "")
    .map(([rotulo, valor]) => `${rotulo}: ${valor?.trim()}`)
    .join(" · ");
}

/** Último pago informado. Un campo que no vino no se pinta. */
export interface UltimoPagoImpuesto {
  anio?: number | null;
  valor?: number | null;
  fecha?: string | null;
}

/**
 * Impuesto vehicular. `tiene_deuda` confirma la deuda. `monto_total` falta cuando no se informó valor (tampoco es 0).
 * Los opcionales solo vienen si la fuente los trajo.
 */
export interface ResultadoImpuestoDetalle {
  tiene_deuda?: boolean;
  monto_total?: number | null;
  vigencias: VigenciaImpuestoDetalle[];
  intereses_mora?: number | null;
  sanciones?: number | null;
  avaluo_comercial?: number | null;
  ultimo_pago?: UltimoPagoImpuesto | null;
  /** Deprecated (contrato-api.md B1): el front no lo usa ni lo manda; usa `tiene_liquidacion_consolidada`. */
  liquidacion_consolidada_id?: string | null;
  /** Hay PDF de la liquidación consolidada. */
  tiene_liquidacion_consolidada?: boolean;
  /** Hay PDF de paz y salvo. El id no llega al navegador. */
  tiene_paz_y_salvo?: boolean;
  /** Otros PDF del portal (contrato 1.13.0; hoy Bolívar). Respuestas viejas no lo traen: leer con `documentosPortalDe`. */
  documentos_portal?: DocumentoPortalImpuesto[];
  /** Hay constancia de consulta de FLIT (hoy Antioquia al día). No es paz y salvo. Leer con `tieneConstanciaConsulta`. */
  tiene_constancia_consulta?: boolean;
  /** La fuente no leyó todas las vigencias (omitido si false). */
  dato_parcial?: boolean;
  periodo_certificacion?: string | null;
  fecha_consulta?: string | null;
}

export type TipoDocumentoPortal = "HISTORIAL_PAGOS" | "ESTADO_CUENTA" | "NOTIFICACION";

/** PDF del portal aparte de liquidaciones y paz y salvo (contrato 1.13.0). Ninguno es paz y salvo. El id no llega al navegador. */
export interface DocumentoPortalImpuesto {
  tipo: TipoDocumentoPortal;
  /** Vigencia, si el portal la da (notificaciones). */
  anio: number | null;
  numero: string | null;
  /** «AAAA-MM-DD». */
  fecha: string | null;
  descripcion: string | null;
  tiene_archivo: boolean;
}

/** Documento leído con su posición 1-based en el orden recibido: se descarga como `documento-<posicion>`. */
export interface DocumentoPortalLeido extends DocumentoPortalImpuesto {
  posicion: number;
}

/** El BFF admite `documento-1` a `documento-20`; uno más allá no se puede pedir. */
export const MAX_DOCUMENTOS_PORTAL = 20;
export const TITULO_DOCUMENTOS_PORTAL = "Documentos del portal";
export const ACLARACION_ESTADO_CUENTA = "No es paz y salvo";
export const FRASE_PDF_NO_DISPONIBLE = "PDF no disponible";
export const TEXTO_CONSTANCIA_CONSULTA = "Constancia de consulta (no es un documento oficial)";

const TIPOS_DOCUMENTO_PORTAL: ReadonlySet<string> = new Set<TipoDocumentoPortal>(["HISTORIAL_PAGOS", "ESTADO_CUENTA", "NOTIFICACION"]);

/**
 * Documentos del portal leídos a la defensiva: ausente o no arreglo ⇒ []; un tipo desconocido se descarta sin correr la
 * posición de los demás; un campo de otro tipo ⇒ null; más allá de la posición 20 quedan sin archivo.
 */
export function documentosPortalDe(resultado: ResultadoImpuestoDetalle): DocumentoPortalLeido[] {
  const documentos: unknown = resultado.documentos_portal;
  if (!Array.isArray(documentos)) return [];
  const leidos: DocumentoPortalLeido[] = [];
  documentos.forEach((d: unknown, i) => {
    if (typeof d !== "object" || d === null) return;
    const doc = d as Record<string, unknown>;
    if (typeof doc.tipo !== "string" || !TIPOS_DOCUMENTO_PORTAL.has(doc.tipo)) return;
    const posicion = i + 1;
    leidos.push({
      posicion,
      tipo: doc.tipo as TipoDocumentoPortal,
      anio: typeof doc.anio === "number" ? doc.anio : null,
      numero: textoONulo(doc.numero),
      fecha: textoONulo(doc.fecha),
      descripcion: textoONulo(doc.descripcion),
      tiene_archivo: doc.tiene_archivo === true && posicion <= MAX_DOCUMENTOS_PORTAL,
    });
  });
  return leidos;
}

/** Hay constancia de consulta (ausente ⇒ false). */
export function tieneConstanciaConsulta(resultado: ResultadoImpuestoDetalle): boolean {
  return resultado.tiene_constancia_consulta === true;
}

/** «Historial de pagos», «Estado de cuenta» o «Notificación <año>» (sin año, «Notificación»). */
export function etiquetaDocumentoPortal(documento: Pick<DocumentoPortalImpuesto, "tipo" | "anio">): string {
  if (documento.tipo === "HISTORIAL_PAGOS") return "Historial de pagos";
  if (documento.tipo === "ESTADO_CUENTA") return "Estado de cuenta";
  return documento.anio === null ? "Notificación" : `Notificación ${documento.anio}`;
}

export const FRASE_DEUDA_SIN_VALOR = "Deuda sin valor informado";
export const FRASE_SIN_DEUDA = "Sin deuda";
export const FRASE_DATO_PARCIAL = "Dato parcial. El monto que trajo la fuente no se confirma y no se muestra.";
export const FRASE_DEUDA_DATO_PARCIAL = "Con deuda (dato parcial): la fuente no leyó todas las vigencias.";
export const FRASE_AL_DIA_DATO_PARCIAL = "Al día (dato parcial): la fuente no entregó el documento completo.";
export const FRASE_AL_DIA_SIN_DOCUMENTO = "Al día. El portal no entregó documento de paz y salvo.";

/**
 * Frase del impuesto cuando no hay un monto que afirmar (o la deuda es un dato parcial). Null si el total informado se muestra
 * tal cual.
 */
export function fraseImpuesto(resultado: ResultadoImpuestoDetalle): string | null {
  if (resultado.tiene_deuda && resultado.dato_parcial) return FRASE_DEUDA_DATO_PARCIAL;
  if (resultado.tiene_deuda === false && resultado.dato_parcial) return FRASE_AL_DIA_DATO_PARCIAL;
  const sinMonto = resultado.monto_total === null || resultado.monto_total === undefined || resultado.monto_total === 0;
  if (resultado.tiene_deuda && sinMonto) return FRASE_DEUDA_SIN_VALOR;
  if (resultado.tiene_deuda === false && sinMonto) return FRASE_SIN_DEUDA;
  return null;
}

export interface ResultadoRuntPersona {
  inscrito: boolean;
  estado_conductor: string | null;
  licencias: { categoria: string | null; estado: string | null; vigente_hasta: string | null }[];
}

export interface ResultadoRues {
  encontrada: boolean;
  estado_matricula: string | null;
  ultima_renovacion: string | null;
}

export type ConsultaPersona = "RUNT_PERSONA" | "RUES" | "SIMIT";
export type EstadoPersona = "OK" | "ERROR" | "SIN_RESULTADO";

export interface PersonaDetalle {
  orden: number;
  rol: "PROPIETARIO" | "LOCATARIO";
  tipo_documento: string;
  /** «****» más los cuatro últimos caracteres. La grilla usa este valor. */
  documento_enmascarado: string;
  /** Número completo en el detalle de la consulta. Si falta, se muestra el enmascarado. */
  documento?: string | null;
  declarado_por_cliente: boolean;
  consulta: ConsultaPersona | null;
  estado: EstadoPersona;
  tipo_error: string | null;
  consultado_en: string | null;
  resultado: ResultadoRuntPersona | ResultadoRues | ResultadoSimitDetalle | null;
  /** Respuesta completa de la fuente para esta persona (HU #14087 AC8); ver `DetalleCelda.respuesta_fuente`. */
  respuesta_fuente?: RespuestaFuenteCompleta | null;
  /**
   * Respuesta íntegra del proveedor para esta persona (HU #14154 RUNT persona y RUES; HU #14184 SIMIT propietario y
   * locatario): el JSON del proveedor ya parseado, sin quitar nada (ids internos, firma y campos técnicos incluidos).
   * Ausente o null en consultas anteriores al cambio, servidas desde caché o llenadas a mano. La pintan
   * FUENTES_RESPUESTA_PROVEEDOR.
   */
  respuesta_proveedor?: RespuestaProveedor | null;
}

/** JSON del proveedor tal cual: normalmente un objeto, pero se trata como valor JSON arbitrario por robustez. */
export type RespuestaProveedor = unknown;

/**
 * Respuesta completa de la fuente (HU #14087 AC8 ajustado): el proto-JSON del *Response del rpc, con los nombres snake_case
 * del .proto y los valores por defecto (false, 0, "", []). Ausente o null en consultas anteriores al cambio, reutilizadas sin
 * respuesta o llenadas a mano.
 */
export type RespuestaFuenteCompleta = Record<string, unknown>;

/** Advertencia de la fuente del impuesto (contrato-api.md B1). `texto` es el rótulo del servidor; la vista arma el suyo. */
export interface AdvertenciaImpuestoDetalle {
  tipo: "VALIDACION" | "AVISO";
  /** Campo de la solicitud que no coincide (`vehicleType`, `secretaryCity`…), `otro` o vacío. */
  campo: string;
  anio: number | null;
  texto: string;
  /** `warnings[].code` (`clearance_unavailable`, `payload_mismatch`…). Ausente en una validación. */
  codigo?: string | null;
}

/** Campo que no coincide → frase completa. Uno que no esté, la de «otro». */
const CAMPOS_ADVERTENCIA_IMPUESTO: Readonly<Record<string, string>> = {
  vehicleType: "La clase del vehículo no coincide con la del portal del impuesto.",
  secretaryCity: "La ciudad del organismo no coincide con la del portal del impuesto.",
  secretaryDepartmentCode: "El departamento del organismo no coincide con el del portal del impuesto.",
  vehicleServiceType: "El tipo de servicio del vehículo no coincide con el del portal del impuesto.",
  vehicleFuelType: "El combustible del vehículo no coincide con el del portal del impuesto.",
  vehicleBrand: "La marca del vehículo no coincide con la del portal del impuesto.",
  vehicleModel: "El modelo del vehículo no coincide con el del portal del impuesto.",
  OwnerName: "El nombre del propietario no coincide con el del portal del impuesto.",
  DocumentNumber: "El documento del propietario no coincide con el del portal del impuesto.",
  otro: "Un dato enviado no coincide con el del portal del impuesto.",
};

/** Código de `warnings[].code` → frase. Un código que no esté queda en el aviso genérico. */
const AVISOS_IMPUESTO: Readonly<Record<string, string>> = {
  clearance_unavailable: "El portal no entregó el documento de paz y salvo.",
  pdf_download_failed: "El portal no entregó el PDF de la liquidación.",
  file_download_failed: "El portal no entregó el PDF de la liquidación.",
  s3_error: "El documento del impuesto no se pudo guardar.",
  period_not_liquidable: "Hay una vigencia pendiente, pero el portal no permite liquidarla.",
  periodo_en_cobro: "Hay una vigencia en cobro.",
  periodo_en_cobro_coactivo: "Hay una vigencia en cobro coactivo.",
  vehiculo_no_encontrado: "El vehículo no aparece en el portal del impuesto.",
  payload_mismatch: "Un dato enviado no coincide con el del portal del impuesto.",
};

const AVISOS_CON_VIGENCIA = new Set(["period_not_liquidable", "periodo_en_cobro", "periodo_en_cobro_coactivo"]);

/**
 * Texto de una advertencia del impuesto. El código del aviso o el campo que no coincide, en español. Nunca el valor
 * enviado ni el del portal (ni siquiera el `texto` del servidor, que puede traer el mensaje crudo).
 */
export function textoAdvertenciaImpuesto(advertencia: AdvertenciaImpuestoDetalle): string {
  const campo = Object.hasOwn(CAMPOS_ADVERTENCIA_IMPUESTO, advertencia.campo) ? CAMPOS_ADVERTENCIA_IMPUESTO[advertencia.campo] : CAMPOS_ADVERTENCIA_IMPUESTO.otro;
  const codigo = advertencia.codigo ?? "";
  const desajusteConCampo = codigo === "payload_mismatch" && advertencia.campo !== "" && advertencia.campo !== "otro";
  if (advertencia.tipo === "VALIDACION" || desajusteConCampo) return campo;
  if (Object.hasOwn(AVISOS_IMPUESTO, codigo)) {
    const aviso = AVISOS_IMPUESTO[codigo];
    return advertencia.anio !== null && advertencia.anio !== undefined && AVISOS_CON_VIGENCIA.has(codigo)
      ? `${aviso.slice(0, -1)} (${advertencia.anio}).`
      : aviso;
  }
  if (advertencia.tipo === "AVISO")
    return advertencia.anio !== null && advertencia.anio !== undefined
      ? `El portal del impuesto informó un aviso sobre la vigencia ${advertencia.anio}.`
      : "El portal del impuesto informó un aviso.";
  return campo;
}

export interface DetalleCelda {
  id: string;
  vehiculo_id: string;
  /** Placa del vehículo o, si no tiene, su VIN (HU #14087). */
  identificador: string;
  /** Nombre del lote (diagnóstico) al que pertenece la celda (HU #14087). */
  nombre_diagnostico: string;
  fuente: Fuente;
  estado: EstadoCelda;
  motivo_na: MotivoNa | null;
  tipo_error: string | null;
  dato_obtenido_en: string | null;
  reutilizada: boolean;
  /** Solo RUNT, SIMIT_VEHICULO, AVALUO e IMPUESTO_DEPARTAMENTAL con la celda COMPLETADO; se discrimina por `fuente`. */
  resultado: ResultadoRuntDetalle | ResultadoSimitDetalle | ResultadoAvaluoDetalle | ResultadoImpuestoDetalle | null;
  /** Solo en las fuentes de persona; una entrada por persona del rol, en orden. */
  personas: PersonaDetalle[] | null;
  /** Respuesta completa de la fuente (HU #14087 AC8 ajustado); si falta, el detalle muestra `resultado` con un aviso. */
  respuesta_fuente?: RespuestaFuenteCompleta | null;
  /**
   * Respuesta íntegra del proveedor a nivel de celda (HU #14183 / #14184). Misma semántica que
   * `PersonaDetalle.respuesta_proveedor`. Solo se llena en SIMIT_VEHICULO; en propietario y locatario vive en
   * `personas[].respuesta_proveedor`. Null si no hay crudo, no es JSON o no es un objeto.
   */
  respuesta_proveedor?: RespuestaProveedor | null;
  /** Impuesto en ERROR con dato parcial: se rotula y no se muestra el monto. Ausente si es false. */
  dato_parcial?: boolean;
  /** Solo IMPUESTO_DEPARTAMENTAL, en COMPLETADO y en ERROR; null en las demás fuentes. */
  advertencias?: AdvertenciaImpuestoDetalle[] | null;
  /** HU #14563 B5. Auditoría saneada; ausente o null en el API anterior o sin intentos no manuales. */
  auditoria?: AuditoriaConsulta | null;
  /** Solo IMPUESTO_DEPARTAMENTAL: nombre del departamento del organismo. Null si el catálogo no lo reconoce. */
  departamento?: string | null;
  /** Solo IMPUESTO_DEPARTAMENTAL: secretaría (organismo de tránsito que dejó el RUNT). */
  secretaria?: string | null;
  /**
   * HU #14959 D5 (1.10.0). Solo IMPUESTO_DEPARTAMENTAL, ausente en las demás fuentes o si la celda no armó una consulta: de
   * dónde salió el contacto del propietario enviado al impuesto. Nunca trae los datos de contacto.
   */
  contacto_impuesto?: ContactoImpuestoAplicado;
}

/** Origen de un dato de contacto del propietario en la consulta de impuesto (ContactoImpuestoAplicado, 1.10.0). */
export type OrigenDatoContacto = "RUNT" | "CONFIGURACION" | "NINGUNO";

/** ContactoImpuestoAplicado (Diagnóstico 1.10.0, D5, D7=b): el contacto de la compañía solo completa lo que el RUNT no trae. */
export interface ContactoImpuestoAplicado {
  estado: "APLICADO" | "SIN_CONFIGURACION" | "NO_DISPONIBLE";
  /** Nombre del contacto de la configuración (p. ej. General); null si estado no es APLICADO. */
  contacto: string | null;
  direccion: OrigenDatoContacto;
  correo: OrigenDatoContacto;
  telefono: OrigenDatoContacto;
}

const ESTADO_ORIGEN_CONTACTO: Partial<Record<ContactoImpuestoAplicado["estado"], string>> = {
  NO_DISPONIBLE: "Contacto: RUNT (configuración no disponible)",
  SIN_CONFIGURACION: "Contacto: RUNT (sin contacto configurado)",
};

/**
 * Líneas de «Origen del contacto del propietario» (Gherkin D5): «Correo: configuración de la compañía (General)», «Correo:
 * RUNT», «Contacto: RUNT (configuración no disponible)». Solo el origen, nunca el dato. Un origen fuera del enum se lee como
 * «ninguno».
 *
 * @example
 * lineasOrigenContacto({ estado: "APLICADO", contacto: "General", direccion: "RUNT", correo: "CONFIGURACION", telefono: "NINGUNO" })
 * // → ["Dirección: RUNT", "Correo: configuración de la compañía (General)", "Teléfono: ninguno"]
 */
export function lineasOrigenContacto(c: ContactoImpuestoAplicado): string[] {
  const configuracion = c.contacto ? `configuración de la compañía (${c.contacto})` : "configuración de la compañía";
  const origen = (o: OrigenDatoContacto) => (o === "RUNT" ? "RUNT" : o === "CONFIGURACION" ? configuracion : "ninguno");
  const estado = Object.hasOwn(ESTADO_ORIGEN_CONTACTO, c.estado) ? ESTADO_ORIGEN_CONTACTO[c.estado] : undefined;
  return [
    ...(estado ? [estado] : []),
    `Dirección: ${origen(c.direccion)}`,
    `Correo: ${origen(c.correo)}`,
    `Teléfono: ${origen(c.telefono)}`,
  ];
}

/** Carga el detalle de una celda; la pantalla de backoffice (F06-H5) pasa la suya con `?empresa=`. */
export type CargadorDetalle = (loteId: string, vehiculoId: string, fuente: Fuente, signal?: AbortSignal) => Promise<DetalleCelda>;

export type TipoErrorDetalle = "NO_DISPONIBLE" | "SIN_PERMISO" | "FALLO";

export interface ErrorDetalle {
  tipo: TipoErrorDetalle;
  titulo: string;
  mensaje: string;
}

/** Feature B (oleada 5) — GET …/consultas/{fuente}/auditoria/pdf: la «Auditoría de consulta» de la celda (compañía). */
export function rutaAuditoriaCeldaPdf(loteId: string, vehiculoId: string, fuente: string): string {
  return `${rutaDetalleCelda(loteId, vehiculoId, fuente as Fuente)}/auditoria/pdf`;
}

/** Ruta del detalle bajo /api/v1/diagnostico. */
export function rutaDetalleCelda(loteId: string, vehiculoId: string, fuente: Fuente): string {
  return `/diagnosticos/${encodeURIComponent(loteId)}/vehiculos/${encodeURIComponent(vehiculoId)}/consultas/${encodeURIComponent(fuente)}`;
}

/** Código de fuente válido (la ruta de la página trae el segmento crudo). */
export const esFuente = (valor: string): valor is Fuente => FUENTES.some((f) => f.codigo === valor);

/** Página del detalle en pestaña nueva (HU #14087): misma forma que la ruta de la API, bajo /diagnosticos. */
export const rutaPaginaDetalle = (loteId: string, vehiculoId: string, fuente: Fuente) => rutaDetalleCelda(loteId, vehiculoId, fuente);

/**
 * GET /diagnosticos/{id}/vehiculos/{vid}/consultas/{fuente}. HU #14562 (seguridad M2, D19): la respuesta completa de la
 * fuente puede traer datos personales, así que no se guarda en la caché del navegador (`cache: "no-store"`).
 */
export const obtenerDetalleCelda: CargadorDetalle = (loteId, vehiculoId, fuente, signal) =>
  apiFetch<DetalleCelda>(rutaDetalleCelda(loteId, vehiculoId, fuente), { method: "GET", signal, cache: "no-store" });

/** 404 → no disponible (otra compañía, otro lote o fuente sin celda); 403 → sin permiso; el resto, el mensaje de la API. */
export function traducirErrorDetalle(error: unknown): ErrorDetalle {
  if (error instanceof ApiError && error.status === 404)
    return { tipo: "NO_DISPONIBLE", titulo: "Este detalle no está disponible", mensaje: "La consulta no existe o no tienes acceso a ella." };
  if (error instanceof ApiError && error.status === 403)
    return { tipo: "SIN_PERMISO", titulo: "No tienes permiso para ver este detalle", mensaje: "Pídele acceso al administrador de tu compañía." };
  return { tipo: "FALLO", titulo: "No se pudo cargar el detalle", mensaje: error instanceof Error ? error.message : "Intenta de nuevo en un momento." };
}

const TIPOS_ERROR: Record<string, string> = {
  TIMEOUT: "La fuente no respondió a tiempo.",
  RED: "No hubo conexión con la fuente.",
  HTTP_5XX: "La fuente no estaba disponible.",
  FUENTE_NO_DISPONIBLE: "La fuente no estaba disponible.",
  RESPUESTA_INVALIDA: "La fuente respondió con datos que no se pudieron leer.",
  ESTADO_NO_OK: "La fuente rechazó la consulta.",
  AUTENTICACION: "El proveedor rechazó las credenciales de FLIT. Avísale al administrador para que las renueve; luego puedes reprocesar la consulta.",
  LIMITE_PROVEEDOR: "El proveedor limitó las consultas por ahora. Se reintentará automáticamente.",
  NO_CONECTADO: "Esta fuente no está conectada en este ambiente.",
  PERSONAS_CON_ERROR: "Algunas personas no se pudieron consultar; lo que sí respondió se muestra abajo.",
  BLOQUEADA_POR_RUNT: "Depende del RUNT del vehículo, que también falló. Se resuelve al reprocesar el RUNT.",
  SIN_PLACA: "El vehículo no tiene placa según el RUNT: no se puede consultar.",
  SIN_IDENTIFICADOR: "El vehículo no tiene ni placa ni VIN según el RUNT: no se puede consultar.",
  NO_CONFIRMADO: "El impuesto no quedó confirmado.",
  MODELO_NO_ACEPTADO: "El modelo del vehículo no es aceptado para consultar el impuesto.",
  DOCUMENTO_NO_COINCIDE: "El documento del propietario no coincide con el del impuesto.",
  DOCUMENTO_NO_HOMOLOGADO: "El tipo de documento del propietario no está homologado para el impuesto.",
  VEHICULO_NO_ENCONTRADO: "El vehículo no aparece en el impuesto.",
  VEHICULO_NO_CONSULTABLE: "El vehículo no se puede consultar en el impuesto.",
  VEHICULO_NO_REGISTRADO: "El RUNT no registra el vehículo consultado.",
  REQUIERE_ACTUALIZACION: "El impuesto pide actualizar los datos del vehículo antes de consultar.",
  SIN_DOCUMENTO: "Falta el documento del propietario para consultar el impuesto.",
  SIN_MODELO: "Falta el modelo del vehículo para consultar el impuesto.",
  ORGANISMO_INCOMPLETO: "El organismo de tránsito no tiene municipio para consultar el impuesto.",
  FUENTE_INACTIVA:
    "El portal del departamento está temporalmente deshabilitado. Se reintentó automáticamente sin éxito; intenta de nuevo más tarde.",
  SIN_NOMBRE_PROPIETARIO: "Falta el nombre del propietario para consultar el impuesto.",
  CREDENCIAL_NO_CONFIGURADA: "Credencial de impuesto no configurada para la compañía.",
  NO_CONFIRMADO_TIEMPO: "El portal del departamento tardó demasiado en responder. Se reintentó automáticamente sin éxito.",
  PROPIETARIO_NO_COINCIDE: "Los datos del propietario no coinciden con los del portal del departamento. Revisa el documento del propietario.",
  PORTAL_RECHAZO: "El portal del departamento rechazó la consulta de esta placa.",
  PORTAL_FALLO: "El portal del departamento falló al responder. Puedes relanzar la placa.",
  PORTAL_CAMBIO: "El portal del departamento cambió y no se pudo completar la consulta. Lo revisa soporte técnico.",
  PORTAL_TIEMPO: "El portal del departamento tardó demasiado en responder. Puedes relanzar la placa.",
  PORTAL_ACCESO: "No se pudo ingresar al portal. Lo resuelve operación.",
  PLACA_NO_INSCRITA: "La placa no se encuentra inscrita en el portal del departamento o no tiene vigencias pendientes.",
  CAPTCHA_BLOQUEADO: "El portal del departamento bloqueó el ingreso. Se reintentó automáticamente sin éxito.",
  SOLICITUD_INVALIDA:
    "Los datos enviados para esta placa no son válidos. Revisa el contacto de impuesto del departamento: el portal exige correo, teléfono o dirección y alguno no llegó.",
};

/** Texto claro del tipo_error de la celda o de una persona; un código desconocido no se muestra crudo. */
export function textoTipoError(codigo: string | null): string {
  return (codigo && TIPOS_ERROR[codigo]) || "La fuente respondió con un error.";
}

const MOTIVOS_NA: Record<MotivoNa, string> = {
  SERVICIO_PUBLICO: "Vehículo de servicio público: no paga impuesto vehicular",
  DEPARTAMENTO_NO_SOPORTADO: "La liquidación del impuesto aún no está disponible para el departamento donde está matriculado el vehículo.",
  SIN_DOCUMENTO_LOCATARIO: "El RUNT no reporta locatario: no hay a quién consultar.",
  YA_LIQUIDADA_HOY: "Ya consultado hoy: paz y salvo",
  EN_CURSO_HOY: "Consulta de impuesto en curso hoy",
};

/** Texto del motivo de una N/A. */
export function textoMotivoNa(motivo: MotivoNa | null): string {
  return (motivo && MOTIVOS_NA[motivo]) || "Esta consulta no aplica a este vehículo.";
}

const PESOS = new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0, minimumFractionDigits: 0 });

/** Pesos colombianos sin decimales: «$ 500.000»; sin valor, «—». */
export function formatearPesos(valor: string | number | null): string {
  if (valor === null || valor === "") return "—";
  const numero = typeof valor === "number" ? valor : Number(valor);
  return Number.isFinite(numero) ? PESOS.format(numero).replace(/\s/g, " ") : "—";
}

/** «AAAA-MM-DD» → «DD/MM/AAAA»; cualquier otra forma, tal cual. */
export function fechaCorta(fecha: string | null): string {
  if (!fecha) return "—";
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(fecha);
  return m ? `${m[3]}/${m[2]}/${m[1]}` : fecha;
}

/** Fuentes cuyo detalle es una sección por persona. */
export const FUENTES_PERSONA: ReadonlySet<Fuente> = new Set<Fuente>(["RUNT_PROPIETARIO", "RUNT_LOCATARIO", "SIMIT_PROPIETARIO", "SIMIT_LOCATARIO"]);

/**
 * Fuentes cuyas personas pintan la respuesta íntegra del proveedor (HU #14154 y HU #14184): RUNT de persona, RUES en los
 * NIT, y SIMIT de propietario y locatario. El vehículo SIMIT pinta `DetalleCelda.respuesta_proveedor`, no esta lista.
 */
export const FUENTES_RESPUESTA_PROVEEDOR: ReadonlySet<Fuente> = new Set<Fuente>([
  "RUNT_PROPIETARIO",
  "RUNT_LOCATARIO",
  "SIMIT_PROPIETARIO",
  "SIMIT_LOCATARIO",
]);
