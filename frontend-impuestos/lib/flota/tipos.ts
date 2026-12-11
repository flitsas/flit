// Contrato de flota (HU #14960). Módulo ÚNICO de tipos de las rutas nuevas de core-impuestos 1.4.0: carga asíncrona,
// placas por última ejecución, ejecuciones con señales, liquidar ahora, RUNT completo, contactos por departamento,
// reportes de flota, pagos, gerencial, alertas y configuración de alertas. Mientras el OpenAPI 1.4.0 no esté publicado,
// la forma sale de docs/impuestos/plan-correccion-flota-2026-12-10.md (C.0, 1b, 2b-2h, 3a-3f, 4, 9-11, D, E y anexo I).
// Si el contrato real difiere, se ajusta aquí y en lib/flota/api.ts; las pantallas no repiten estas formas.
// Un monto `null` es «Sin dato» y nunca suma como 0. Ninguna forma trae documento ni nombre del propietario, salvo el
// cuerpo del RUNT completo (D14), que solo se pinta en el visor y nunca se exporta.
import type { ClaseError, Departamento, EstadoItem, Periodo, Recibo, ResultadoStatus } from "@/lib/liquidaciones/tipos";

export type { Pagina } from "@/lib/liquidaciones/tipos";

// ── Carga asíncrona (A4/A5) ──────────────────────────────────────────────────────────────────────────────────────────

export type EstadoTrabajoCarga = "PENDIENTE" | "PROCESANDO" | "LISTA" | "ERROR";

export interface TrabajoCarga {
  id: string;
  liquidacionId: string;
  estado: EstadoTrabajoCarga;
  procesadas: number;
  total: number;
  /** A4: texto en español del mapa de códigos. `mensaje` es el nombre anterior del campo (rama b9d1115c9). */
  mensajeAmigable?: string | null;
  mensaje?: string | null;
}

// ── Placas y ejecuciones (B3, B5, B11, C1, C3) ───────────────────────────────────────────────────────────────────────

export type Disparo = "CARGA" | "EXPRESS" | "REPROCESO" | "LIQUIDAR_AHORA";
export type CapaFallo = "RUNT" | "IMPUESTO";
export type OrigenPlaca = "EXPRESS" | "LOTE" | "AMBOS";
/** C5: el resultado `sin_obligacion` (con motivo) se suma a los de la 1.3.0. Nunca es paz y salvo. */
export type ResultadoEjecucion = ResultadoStatus;
export type MotivoSinObligacion = "excluido" | "cancelado_o_trasladado";
export type ClaseErrorFlota = ClaseError;

/** Fila de TODAS / POR PLACA: una por placa con su última ejecución (C1, D9). */
export interface PlacaFlota {
  placa: string;
  origen: OrigenPlaca;
  ultimaEjecucion: string | null;
  estado: EstadoItem | null;
  resultadoStatus: ResultadoEjecucion;
  statusMotivo?: MotivoSinObligacion | string | null;
  parcial?: boolean;
  capa: CapaFallo | null;
  errorCodigo: string | null;
  errorClase: ClaseErrorFlota;
  campoFaltante?: string | null;
  mensajeAmigable?: string | null;
  total: number | null;
  ejecuciones: number;
  departamento: Departamento | null;
  liquidacionId: string | null;
  itemId: string | null;
  /** Número de señales activas (B11); 0 o ausente = ninguna. */
  senalesActivas?: number;
  /** Solo en la vista global del Super Admin. */
  empresa?: { id: string; nombre: string } | null;
}

export interface FiltrosPlacas {
  origen: "todas" | "express";
  estado?: string | null;
  capa?: CapaFallo | null;
  desde?: string;
  hasta?: string;
  placa?: string;
  departamento?: string | null;
  page: number;
  pageSize: number;
  orden?: "fecha" | "placa";
}

export type TipoSenal =
  | "VENCIDA"
  | "RECIBO_POR_VENCER"
  | "SIN_FECHA_LIMITE"
  | "DEUDA_CAMBIO"
  | "INDETERMINADA"
  | "COACTIVO_O_EMBARGO"
  | "CAMBIO_PROPIETARIO";

export interface Senal {
  tipo: TipoSenal;
  /** RECIBO_POR_VENCER: días que faltan para la fecha límite del recibo. */
  dias?: number | null;
  /** COACTIVO_O_EMBARGO: `period_not_liquidable` o `receipt_other_holder` (B11). */
  origen?: "period_not_liquidable" | "receipt_other_holder" | string | null;
}

export interface VigenciaEjecucion extends Periodo {
  senales?: Senal[];
}

export interface Ejecucion {
  id: string;
  numero: number;
  disparo: Disparo;
  liquidacion: { id: string; tipo: "INDIVIDUAL" | "MASIVA"; nombreArchivo?: string | null };
  itemId: string;
  iniciadoEn: string;
  terminadoEn: string | null;
  estado: EstadoItem;
  resultadoStatus: ResultadoEjecucion;
  statusMotivo?: MotivoSinObligacion | string | null;
  parcial: boolean;
  capa: CapaFallo | null;
  errorCodigo: string | null;
  errorClase: ClaseErrorFlota;
  campoFaltante?: string | null;
  mensajeAmigable?: string | null;
  /** `message` del portal: solo en «Ver detalle técnico» (C4). */
  errorMensaje?: string | null;
  departamento: Departamento | null;
  secretaria?: { nombre: string | null; ciudad: string | null } | null;
  total: number | null;
  vigencias: VigenciaEjecucion[];
  recibos: Recibo[];
  ultimoPago?: { vigencia: number | null; fecha: string | null; monto: number | null } | null;
  origenDireccion?: string | null;
  origenCorreo?: string | null;
  origenTelefono?: string | null;
  contactoNombre?: string | null;
  tieneRunt: boolean;
  iniciadoPor: string | null;
  /** B11: el propietario cambió frente a la ejecución anterior. Nunca trae el nombre ni el documento. */
  cambioPropietario?: boolean;
  senales?: Senal[];
}

export interface PaginaEjecuciones {
  placa: string;
  departamento?: Departamento | null;
  items: Ejecucion[];
  total: number;
  page: number;
  pageSize: number;
}

export interface LiquidarAhoraRespuesta {
  liquidacionId: string;
  itemId: string;
}

export interface ReprocesoRespuesta {
  aceptadas: number;
  rechazadas: Array<{ placa: string; motivo: string }>;
}

/** C7: secciones del RUNT por nombre. `cuerpo` es la forma anterior (rama b9d1115c9). */
export interface RespuestaRunt {
  consultaId?: string;
  disponible?: boolean;
  secciones?: Record<string, unknown> | null;
  cuerpo?: unknown;
}

// ── Contactos por departamento (D2/D6) ───────────────────────────────────────────────────────────────────────────────

export interface ContactoLiquidacion {
  id: string;
  nombre: string;
  aplicaTodos: boolean;
  departamentos: string[];
  direccion: string | null;
  municipioCodigo?: string | null;
  correo: string | null;
  telefono: string | null;
}

export type ContactoEntrada = Omit<ContactoLiquidacion, "id">;

export interface CoberturaContactos {
  totalDepartamentos: number;
  conContacto: number;
  usanGeneral: number;
  departamentos: Array<{ codigo: string; nombre: string; contactoId: string | null; contactoNombre: string | null }>;
}

// ── Pagos (E8/E9) ────────────────────────────────────────────────────────────────────────────────────────────────────

export type FuentePago = "INFERIDO" | "PORTAL" | "MANUAL" | "IMPORTACION";

export interface PagoEntrada {
  placa: string;
  vigencia: number;
  fechaPago: string;
  monto: number;
  referencia?: string | null;
}

export interface VistaPreviaPagos {
  importacionId: string;
  validas: Array<{ fila: number; placa: string; vigencia: number; fechaPago: string; monto: number }>;
  rechazadas: Array<{ fila: number; placa: string; motivo: string }>;
}

// ── Gerencial (F2-F11, G3) ───────────────────────────────────────────────────────────────────────────────────────────

export interface FiltrosGerencial {
  anio: number;
  departamento?: string | null;
  energia?: string | null;
}

export interface Kpi {
  clave: string;
  nombre: string;
  valor: number | null;
  porcentajeInformado: number | null;
  porcentajeInferido: number | null;
  vigenciasSinDato: number;
}

export interface KpisGerencial {
  anio: number;
  /** null = «Sin presupuesto para {anio}» (F3). */
  presupuesto: number | null;
  cascada: { liquidado: number | null; descuentoInformado: number | null; pagado: number | null; pendiente: number | null };
  kpis: Kpi[];
  serieMensual?: Array<{ mes: string; liquidado: number | null; pagado: number | null }>;
}

export interface DescuentosGerencial {
  porDepartamento: Array<{
    codigo: string;
    nombre: string;
    descuentoInformado: number | null;
    /** Bogotá: «sin dato de descuento». */
    sinDatoDescuento: boolean;
    /** Meta, Nariño, Quindío y Norte de Santander: «sin fecha límite del portal». */
    sinFechaLimite: boolean;
  }>;
  recibosPorVencer: Array<{ departamento: string; placas: number; fechaLimite: string; totalADesembolsar: number | null }>;
}

export interface GrupoComposicion {
  etiqueta: string;
  placas: number;
  total: number | null;
}

export interface ComposicionFlota {
  porDepartamento: GrupoComposicion[];
  porServicio: GrupoComposicion[];
  /** null = «No disponible en este ambiente» (G-12). */
  porEnergia: GrupoComposicion[] | null;
  porAntiguedad: GrupoComposicion[] | null;
}

export interface FilaAuditoria {
  obligacionId: string;
  placa: string;
  vigencia: number;
  departamento: string | null;
  estado: string;
  fuentePago: FuentePago | null;
  reglaCierre: string | null;
  /** Fechas de las dos ejecuciones que determinaron el cierre. */
  ejecucionesCierre: Array<{ id: string; fecha: string }>;
  /** Ejecución que cerró la vigencia (drill-down, F10). */
  ejecucionCierreId: string | null;
  total: number | null;
}

export interface ProyeccionGerencial {
  anio: number;
  escenarios: Array<{ clave: "optimista" | "base" | "conservador"; nombre: string; total: number | null }>;
  vehiculosAcantilado?: number;
}

// ── Alertas (G4/G6) y configuración (B14/G8) ─────────────────────────────────────────────────────────────────────────

export interface Alerta {
  id: string;
  tipo: string;
  titulo: string;
  detalle?: string | null;
  placas: string[];
  total?: number | null;
  /** «Liquidar ahora» sobre las placas de la alerta. */
  accionable: boolean;
}

export interface ConfiguracionFlota {
  ventanaReciboPorVencerDias: number;
  umbralReprocesoDetenidoMinutos: number;
  reliquidacionActiva: boolean;
  reliquidacionFrecuenciaDias: number | null;
}
