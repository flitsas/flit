// Tipos de liquidaciones tal como los define contracts/openapi/impuestos.v1.yaml 1.3.0 (componentes ResumenLiquidacion,
// Liquidacion, LiquidacionConItems, Item, ItemDetalle, IntentoItem, Periodo, Recibo y AnalisisCarga). Un monto `null` es «sin dato»
// y nunca suma como 0. Ninguna respuesta trae dirección, correo ni teléfono del propietario.

export type TipoLiquidacion = "INDIVIDUAL" | "MASIVA";

export type EstadoLiquidacion = "CREADO" | "EN_PROCESO" | "COMPLETADO" | "COMPLETADO_CON_NOVEDADES" | "CERRADO_MANUALMENTE";

export type EstadoItem =
  | "PENDIENTE"
  | "CONSULTANDO_RUNT"
  | "REINTENTO_PROGRAMADO"
  | "ENVIANDO"
  | "ENVIADO"
  | "INCIERTO"
  | "INCIERTO_REQUIERE_DECISION"
  | "DATOS_INCOMPLETOS"
  | "DEPARTAMENTO_NO_HABILITADO"
  | "EXITOSO"
  | "ERROR"
  | "SIN_RESULTADO_LOTE_CERRADO"
  /** 1.3.0: el RUNT reporta el vehículo como de servicio público; final, no se relanza, ni error ni exitosa. */
  | "NO_APLICA"
  | "OMITIDA";

export type ResultadoStatus = "con_deuda" | "paz_y_salvo" | "sin_obligacion" | "error" | null;
export type ClaseError = "CORREGIR_DATOS" | "DEPENDE" | "REINTENTABLE" | "GESTION_DIRECTA" | "OPERACION" | null;
export type EstadoRecibo = "PENDIENTE" | "GUARDADO" | "SIN_ARCHIVO" | "PENDIENTE_REINTENTO_MANUAL";
export type MotivoRecibo = "SIN_FILE_ID" | "FILE_MISSING" | "NOT_FOUND" | "STORAGE_UNAVAILABLE" | null;
/**
 * impuestos.v1 1.8.0: además de los recibos de pago y el paz y salvo, los documentos del portal (historial de pagos, estado de
 * cuenta, notificación por vigencia) y la constancia de consulta de FLIT. Esos cuatro se listan aparte (`esDocumentoPortal`).
 */
export type TipoRecibo =
  | "VIGENCIA"
  | "CONSOLIDADO"
  | "PAZ_Y_SALVO"
  | "HISTORIAL_PAGOS"
  | "ESTADO_CUENTA"
  | "NOTIFICACION"
  | "CONSTANCIA_CONSULTA";
export type MotivoFilaInvalida = "PLACA_VACIA" | "PLACA_INVALIDA";

export interface Referencia {
  id: string;
  nombre: string;
}

export interface Contadores {
  exitosas: number;
  conDeuda: number;
  pazYSalvo: number;
  error: number;
  datosIncompletos: number;
  departamentoNoHabilitado: number;
  incierto: number;
  sinResultado: number;
  pendientes: number;
  /** 1.3.0: ítems NO_APLICA (servicio público). */
  noAplica: number;
}

export interface ResumenLiquidacion {
  id: string;
  tipo: TipoLiquidacion;
  estado: EstadoLiquidacion;
  totalItems: number;
  contadores: Contadores;
  creadaEn: string;
  creadaPor: Referencia;
  empresa: Referencia;
  nombreArchivo?: string | null;
  /** Solo en INDIVIDUAL. */
  placa?: string | null;
  /** Solo en INDIVIDUAL (1.1.0, delta 4): id de su único ítem, para enlazar directo al detalle de la placa. */
  itemId?: string | null;
  /** Solo en INDIVIDUAL (1.1.0, delta 4): estado de su único ítem; null en MASIVA. */
  estadoItem?: EstadoItem | null;
  /** Solo en INDIVIDUAL: true si su único ítem es la placa no inscrita (ERROR del portal); null en MASIVA. Opcional: un backend anterior no lo manda. */
  placaNoInscrita?: boolean | null;
}

export interface Liquidacion extends ResumenLiquidacion {
  terminadaEn?: string | null;
  cerradaPor?: Referencia | null;
  cerradaEn?: string | null;
  /** Motivo del cierre manual (1.1.0, delta 5); null si no hubo cierre o no se dio. Texto plano. */
  motivoCierre?: string | null;
  configCopia: { maxRegistrosLote: number; departamentosHabilitados: string[] | null; concurrencia: number };
}

export interface Propietario {
  nombre: string | null;
  documentoTipo: "CC" | "NIT" | "CE" | "PA" | "TI" | "CD" | null;
  documentoNumero: string | null;
}

export interface Departamento {
  codigo: string;
  nombre: string;
  activa?: boolean;
}

/** Secretaría de tránsito de la placa según el RUNT (1.1.0, delta 5); null si el RUNT no la trajo. */
export interface Secretaria {
  nombre: string | null;
  ciudad: string | null;
}

export interface Item {
  id: string;
  liquidacionId: string;
  /** Capa de la falla (1.4.0). `capaFallo` es su alias deprecado y no se lee. */
  capa?: "RUNT" | "IMPUESTO" | null;
  /** Texto amigable del código (1.4.0); el detail técnico nunca viaja. */
  mensajeAmigable?: string | null;
  origenDireccion?: string | null;
  origenCorreo?: string | null;
  origenTelefono?: string | null;
  fila?: number | null;
  placa: string;
  estado: EstadoItem;
  errorCodigo: string | null;
  errorClase: ClaseError;
  errorMensaje?: string | null;
  campoFaltante: string | null;
  departamento: Departamento | null;
  propietario: Propietario | null;
  totalAPagar: number | null;
  resultadoStatus: ResultadoStatus;
  parcial: boolean;
  /** Solo en ítems relanzados antes de la 1.3.0; desde entonces siempre false (relanzar es un intento del mismo ítem). */
  posibleDuplicado: boolean;
  resultadoTardio?: boolean;
  relanzadoDesde?: string | null;
  /** Ítem original del que se relanzó (1.1.0, delta 5; mismo valor que `relanzadoDesde`). */
  relanzadoDesdeItemId?: string | null;
  /** Liquidación (lote) del ítem original (1.2.0), para enlazar /liquidaciones/{id}/items/{itemId}. null si no es un relanzamiento. */
  relanzadoDesdeLiquidacionId?: string | null;
  secretaria?: Secretaria | null;
}

export interface LiquidacionConItems extends Liquidacion {
  items: Item[];
}

export interface Pagina<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/**
 * impuestos.v1 1.6.0: proceso fiscal abierto en la vigencia (`fiscalProcesses[]` del webhook, §4.2.1). Cada campo es texto del
 * portal o null; se pinta siempre como texto.
 */
export interface ProcesoFiscal {
  codigo: string | null;
  descripcion: string | null;
  estado: string | null;
  resolucion: string | null;
}

export interface Periodo {
  periodo: string;
  avaluo: number | null;
  impuesto: number | null;
  sancion: number | null;
  intereses: number | null;
  descuentos: number | null;
  pagosPrevios: number | null;
  totalAPagar: number | null;
  otrosCargos: Array<{ descripcion: string; monto: number | null }>;
  vencimiento: string | null;
  referenciaPago: string | null;
  noLiquidable: boolean;
  /** impuestos.v1 1.6.0: texto del portal por el que la vigencia no se liquida («proceso fiscal»); null si no lo informa. */
  motivoNoLiquidable?: string | null;
  /** impuestos.v1 1.6.0: procesos fiscales de la vigencia; un backend anterior no lo manda y se trata como []. */
  procesosFiscales?: ProcesoFiscal[];
  reciboId?: string | null;
}

export interface Recibo {
  id: string;
  tipo: TipoRecibo;
  periodos: string[];
  estado: EstadoRecibo;
  motivo: MotivoRecibo;
  razon?: string | null;
}

/** Un intento cerrado al relanzar (1.3.0): la foto del ítem en ese momento, sin datos del propietario. */
export interface IntentoItem {
  numero: number;
  estado: EstadoItem;
  errorCodigo: string | null;
  errorMensaje: string | null;
  /** null = «Sin dato» (nunca 0). */
  totalAPagar: number | null;
  /** Cuándo se cerró el intento (el relanzamiento). */
  registradoEn: string;
  /** Nombre de quien relanzó, tal como venía en su token. */
  relanzadoPor: string | null;
}

export interface ItemDetalle extends Item {
  empresa: Referencia;
  creadaPor: Referencia;
  creadaEn: string;
  consultaStatus?: "succeeded" | "partial" | "failed" | null;
  /** `result` del proveedor tal cual (guía §6): warnings, validations, file_errors… null sin resultado. */
  resultado: Record<string, unknown> | null;
  periodos: Periodo[];
  recibos: Recibo[];
  /** Intento en curso (1.3.0): 1 al crear, +1 por relanzamiento. Opcional: un backend anterior no lo manda. */
  numeroIntento?: number;
  /** Intentos cerrados al relanzar (1.3.0), el más reciente primero; [] si nunca se relanzó. Opcional: backend anterior. */
  intentos?: IntentoItem[];
}

export interface AnalisisCarga {
  validas: number;
  duplicadas: number;
  invalidas: Array<{ fila: number; valor: string; motivo: MotivoFilaInvalida }>;
  tope: number;
  superaTope: boolean;
}

export interface FiltrosLiquidaciones {
  tipo: TipoLiquidacion | null;
  estado: EstadoLiquidacion | null;
  desde: string;
  hasta: string;
  placa: string;
  page: number;
  pageSize: number;
}
