// Contrato de flota (HU #14960). Tipos INTERNOS de las pantallas para las rutas nuevas de core-impuestos 1.4.0 (carga
// asíncrona, placas, ejecuciones con señales, liquidar ahora, RUNT completo, contactos, pagos, gerencial y alertas).
// lib/flota/api.ts lee contracts/openapi/impuestos.v1.yaml 1.4.0 y lo adapta a estas formas: si el contrato cambia, se
// toca solo el adaptador.
// Un monto `null` es «Sin dato» y nunca suma como 0. Ninguna forma trae documento ni nombre del propietario, salvo el
// cuerpo del RUNT completo (D14), que solo se pinta en el visor y nunca se exporta.
import type { ClaseError, Departamento, EstadoItem, Periodo, ProcesoFiscal, Recibo, ResultadoStatus } from "@/lib/liquidaciones/tipos";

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
  codigoError?: string | null;
  /** 1.4.0: el trabajo en ERROR se puede reanudar con POST …/reintentar. */
  reintentable?: boolean;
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
  /** Id estable de la última ejecución (1.4.0); null solo en ítems anteriores a 1.4.0 sin intento registrado. */
  ejecucionId?: string | null;
  /** Número de señales activas (B11); 0 o ausente = ninguna. */
  senalesActivas?: number;
  /** Solo en la vista global del Super Admin. */
  empresa?: { id: string; nombre: string } | null;
  /** 1.6.0: situación calculada con la última ejecución exitosa; null si el backend no la manda (anterior a 1.6.0). */
  situacion?: SituacionPlaca | null;
  /** 1.6.0: total de la última ejecución exitosa; null si no hay valor. */
  situacionTotal?: number | null;
  /** 1.6.0: hay una exitosa y la ejecución más reciente, posterior, falló. */
  ultimaFallida?: boolean;
}

/** Situación de una placa (impuestos.v1 1.6.0). */
export type SituacionPlaca = "NO_APLICA" | "COACTIVO" | "CON_DEUDA" | "AL_DIA" | "SIN_OBLIGACION" | "SIN_COBERTURA" | "EN_CURSO" | "SIN_INFORMACION";

/** Valores del query `situacion` de GET /liquidaciones/placas (1.6.0). Sin él, el backend excluye las NO_APLICA. */
export type FiltroSituacion = "CON_DEUDA" | "COACTIVO" | "AL_DIA" | "SIN_OBLIGACION" | "SIN_INFORMACION" | "NO_APLICA";

/** GET /liquidaciones/placas/resumen (1.6.0): conteos de los indicadores y departamentos con placas. */
export interface ResumenPlacas {
  conDeuda: { placas: number; total: number | null; sinValor: number };
  coactivo: { placas: number };
  alDia: { placas: number };
  sinObligacion: { placas: number };
  sinInformacion: { placas: number };
  noAplica: { placas: number };
  departamentos: Array<{ codigo: string; nombre: string; placas: number }>;
}

export interface FiltrosPlacas {
  origen: "todas" | "express";
  estado?: string | null;
  capa?: CapaFallo | null;
  desde?: string;
  hasta?: string;
  placa?: string;
  departamento?: string | null;
  situacion?: FiltroSituacion | null;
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
  /** Texto del servidor (SenalVigencia.texto, 1.4.0); manda sobre el local en COACTIVO_O_EMBARGO. */
  texto?: string | null;
}

export interface VigenciaEjecucion extends Periodo {
  senales?: Senal[];
  /** 1.6.0: siempre arreglo tras el adaptador ([] si el backend no lo manda). */
  procesosFiscales: ProcesoFiscal[];
}

export interface Ejecucion {
  /** `ejecucionId` del contrato (estable); `{itemId}:{numero}` solo si el ítem es anterior a 1.4.0. */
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
  /** Status HTTP de la corrida. Solo lo trae el super admin. */
  errorHttpStatus?: number | null;
  /** Texto del portal o detalle técnico. Solo lo trae el super admin. */
  errorDetalle?: string | null;
  errorClase: ClaseErrorFlota;
  campoFaltante?: string | null;
  mensajeAmigable?: string | null;
  /** Texto del portal: solo en «Ver detalle técnico» del super admin. */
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
  /** 1.4.0: cuerpo_no_disponible | sin_consulta. */
  motivo?: string | null;
  consultadoEn?: string | null;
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
  /** Exactamente 7 dígitos (impuestos.v1 1.7.0). */
  telefono: string | null;
  /** Código DANE de dos dígitos del departamento de la dirección (1.7.0). */
  departamentoDireccion?: string | null;
  /** Solo dígitos, máximo 10 (1.7.0). */
  celular?: string | null;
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

/** PagoEntrada 1.4.0 (POST /gerencial/obligaciones/{obligacionId}/pagos). */
export interface PagoEntrada {
  fecha: string;
  monto: number;
  referencia?: string | null;
}

/** Fila del historial de pagos (PagoObligacion adaptado, D21). `origen`: PORTAL, MANUAL o IMPORTACION. */
export interface PagoHistorial {
  id: string;
  /** Fecha de calendario aaaa-mm-dd. */
  fecha: string;
  monto: number | null;
  referencia: string | null;
  origen: string;
  registradoPor: string | null;
  registradoEn: string | null;
  anulado: boolean;
}

/** AnalisisImportacionPagos 1.4.0; el motivo ya viene en texto. Confirmar vuelve a enviar el mismo archivo. */
export interface VistaPreviaPagos {
  validas: Array<{ fila: number; placa: string; vigencia: number; fecha: string; monto: number }>;
  rechazadas: Array<{ fila: number; placa: string; motivo: string }>;
  registradas: number;
}

// ── Gerencial (F2-F11, G3) ───────────────────────────────────────────────────────────────────────────────────────────

export interface FiltrosGerencial {
  anio: number;
  departamento?: string | null;
  energia?: string | null;
  /** PARTICULAR, PUBLICO, OFICIAL u OTRO (FiltroGerencialServicio). */
  servicio?: string | null;
  /** 0-2, 3, 4 o 5+ (G-6, contrato 1.5.0). */
  antiguedad?: string | null;
  /** EstadoObligacion; el contrato 1.5.0 solo lo admite en la auditoría y su exportación. */
  estado?: string | null;
}

export interface Kpi {
  clave: string;
  nombre: string;
  /** PESOS o PORCENTAJE (KpiGerencial.unidad). */
  unidad: "PESOS" | "PORCENTAJE";
  valor: number | null;
  porcentajeInformado: number | null;
  porcentajeInferido: number | null;
  vigenciasSinDato: number;
}

/** Fila de la tabla «Resumen por departamento» (C-API-3). */
export interface DepartamentoGerencial {
  codigo: string;
  nombre: string;
  placas: number | null;
  liquidadoPleno: number | null;
  liquidado: number | null;
  pagado: number | null;
  descuentoCapturado: number | null;
  pendiente: number | null;
}

/** Punto de la serie mensual acumulada (C12): liquidado pleno frente a pagado real, por mes de pago. */
export interface PuntoSerieMensual {
  mes: string;
  liquidadoPlenoAcum: number | null;
  pagadoAcum: number | null;
  pagadoInformadoAcum: number | null;
  pagadoInferidoAcum: number | null;
}

export interface CostoPromedioGrupo {
  grupo: string;
  placas: number | null;
  promedio: number | null;
}

export interface KpisGerencial {
  anio: number;
  /** Última observación incluida (C-API-1); null si no llegó. */
  fechaCorte: string | null;
  totalPlacas: number | null;
  /** null = «Sin presupuesto para {anio}» (F3). */
  presupuesto: number | null;
  cascada: {
    liquidadoPleno: number | null;
    liquidado: number | null;
    descuentoInformado: number | null;
    descuentoCapturado: number | null;
    descuentoDisponible: number | null;
    pagado: number | null;
    pendiente: number | null;
    moraRealizada: number | null;
    moraEnCurso: number | null;
    /** G-2: el presupuesto se prorrateó por los vehículos del filtro. */
    presupuestoProrrateado: boolean;
    /** Vista global: compañías sin presupuesto, fuera de la ejecución (C5). */
    companiasSinPresupuesto: number | null;
  };
  kpis: Kpi[];
  conteoPorEstado: Array<{ estado: string; placas: number }>;
  deudaSinCuantificar: { vigencias: number | null; placas: number | null } | null;
  porDepartamento: DepartamentoGerencial[];
  serieMensual: PuntoSerieMensual[];
  riesgoInminente: { placas: number | null; total: number | null; descuento: number | null } | null;
  cobertura: { cubiertas: number | null; activas: number | null; porcentaje: number | null } | null;
  ejecucion: { presupuesto: number | null; comprometido: number | null; porcentaje: number | null; holgura: number | null } | null;
  /** Σ impuesto pleno / placas con dato (C11). */
  costoPromedio: number | null;
  costoPromedioPorEnergia: CostoPromedioGrupo[];
  costoPromedioPorAntiguedad: CostoPromedioGrupo[];
}

export interface DescuentosGerencial {
  fechaCorte: string | null;
  totalPlacas: number | null;
  /** Ventana de la alerta de la compañía (D5); null si no llegó. */
  ventanaDias: number | null;
  porDepartamento: Array<{
    codigo: string;
    nombre: string;
    descuentoInformado: number | null;
    /** Bogotá: «sin dato de descuento». */
    sinDatoDescuento: boolean;
    /** Meta, Nariño, Quindío y Norte de Santander: «sin fecha límite del portal». */
    sinFechaLimite: boolean;
  }>;
  /** Agrupados por departamento y fecha límite, ordenados por días restantes (urgencia). */
  recibosPorVencer: Array<{
    departamento: string;
    placas: number;
    fechaLimite: string;
    dias: number | null;
    totalADesembolsar: number | null;
    descuentoInformado: number | null;
  }>;
}

export interface GrupoComposicion {
  clave?: string | null;
  etiqueta: string;
  placas: number;
  total: number | null;
  placasGravadas?: number | null;
  promedioPorVehiculo?: number | null;
}

export interface SegmentoServicioEnergia {
  servicio: string;
  energia: string;
  placas: number | null;
  avaluoPromedio: number | null;
  impuestoPromedio: number | null;
  total: number | null;
}

export interface ComposicionFlota {
  fechaCorte?: string | null;
  totalPlacas?: number | null;
  porDepartamento: GrupoComposicion[];
  porServicio: GrupoComposicion[];
  /** null = «No disponible en este ambiente» (G-12). */
  porEnergia: GrupoComposicion[] | null;
  porAntiguedad: GrupoComposicion[] | null;
  /** null = sin atributos (G-12). */
  matrizServicioEnergia?: SegmentoServicioEnergia[] | null;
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
  /** Contrato 1.5.0 (C-API-4, C-API-9); null si no llegó. */
  impuestoPleno?: number | null;
  totalInicial?: number | null;
  valorPagado?: number | null;
  avaluo?: number | null;
  servicio?: string | null;
  energia?: string | null;
  antiguedad?: string | null;
  diferencia?: number | null;
  tipoDiferencia?: "AHORRO" | "MORA" | null;
}

/** Parámetros del simulador de la proyección (G-8: cálculo en el servidor). */
export interface ParametrosProyeccion {
  ipc: number;
  vehiculosNuevos: number;
  porcentajeElectricos: number;
}

export interface ProyeccionGerencial {
  anio: number;
  fechaCorte?: string | null;
  totalPlacas?: number | null;
  /** Cierre estimado del año en curso. */
  cierreActual?: number | null;
  escenarios: Array<{
    /** «simulado» llega cuando se envía `ipc` (simulador) y reemplaza al base del catálogo en la pantalla. */
    clave: "optimista" | "base" | "conservador" | "simulado";
    nombre: string;
    ipc?: number | null;
    total: number | null;
    variacionVsCierre?: number | null;
  }>;
  porEnergia?: Array<{ energia: string; actual: number | null; proyectado: number | null }>;
  vehiculosAcantiladoEco?: Array<{ placa: string; energia: string | null; departamento: string | null; edad?: number | null }>;
  ahorroBeneficios?: number | null;
  /** G-5: placas con servicio null que entran en la proyección marcadas como «sin dato». */
  placasSinDatoServicio?: number | null;
  vehiculosAcantilado?: number;
}

// ── Alertas (G4/G6) ─────────────────────────────────────────────────────────────────────────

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
