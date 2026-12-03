// Cliente tipado del BFF del portal (contrato: docs/design/PERSONA-NATURAL-arquitectura-y-contratos.md §6.1). Una sola
// puerta de salida: todas las pantallas llaman a estas funciones y ninguna conoce URLs ni cabeceras. El navegador habla
// con el proxy del mismo host (/api/v1/persona-natural), que guarda la sesión del trámite en una cookie HttpOnly.
// Los tipos siguen los DTO reales de core-personanatural (JSON en camelCase).
import { errorDeRespuesta } from "./errores";

export const BASE_BFF = "/api/v1/persona-natural";

// ── Catálogos (GET /organismos y /tipos-tramite) ─────────────────────────────────────────────────────────────────

export interface Organismo {
  id: string;
  nombre: string;
  codigo?: string;
  municipio?: string;
  departamento?: string;
  enlaceTarifas?: string;
}

export interface TipoTramite {
  code: string;
  name: string;
  family: string;
  version: number;
  disponible: boolean;
  motivoNoDisponible?: string;
}

// ── Configuración publicada del portal (GET /configuracion, HU #14073) ───────────────────────────────────────────

export interface PreguntaPublicada {
  id: string;
  pregunta: string;
  respuesta: string;
  orden: number;
}

export interface BannerPublicado {
  id: string;
  titulo: string;
  /** Texto alternativo obligatorio de la imagen. */
  textoAlternativo: string;
  enlaceUrl?: string | null;
  orden: number;
  /** Ruta relativa del BFF que sirve la imagen; `?v=` lleva la versión de la imagen. */
  imagenUrl: string;
}

/** `codigo`: POLITICA_DATOS, TERMINOS, CONTACTO_VENTAS o VIDEO. Sin `conDocumento` el portal conserva su aviso actual. */
export interface EnlacePublicado {
  codigo: string;
  url?: string | null;
  conDocumento: boolean;
}

export interface SoportePublicado {
  correo?: string | null;
  telefono?: string | null;
  horario?: string | null;
}

/** `version` «0» = nada publicado: el portal conserva su contenido fijo. Son GET anónimos: no viaja ningún dato del ciudadano. */
export interface ConfiguracionPortal {
  version: string;
  publicadoEn?: string | null;
  preguntas: PreguntaPublicada[];
  banners: BannerPublicado[];
  enlaces: EnlacePublicado[];
  soporte: SoportePublicado;
  borradorVigenciaDias?: number | null;
  /** Solo en pruebas locales (interruptor del BFF apagado por defecto). */
  pruebas?: { omitirIdentidad?: boolean } | null;
}

// ── Cotización (POST /cotizaciones y /cotizaciones/enviar-correo) ────────────────────────────────────────────────

export interface CotizacionRequest {
  organismoId: string;
  tipoCodigo: string;
  /** Conceptos adicionales opcionales (máximo 4). */
  adicionales?: string[];
}

/** Una línea de la prefactura: el back ya la calculó (el front no tiene precios) y trae su subtítulo. */
export interface LineaCotizacion {
  codigo: string;
  nombre: string;
  subtitulo: string;
  /** Pesos colombianos enteros. */
  valorCop: number;
}

export interface Cotizacion {
  lineas: LineaCotizacion[];
  totalCop: number;
  versionTarifa: string;
  adicionalesNoAplicados: string[];
}

export interface EnviarCotizacionRequest extends CotizacionRequest {
  correo: string;
}

export interface EnvioCotizacion {
  enviado: boolean;
  /** Verdadero si la misma Idempotency-Key ya se había atendido. */
  repetido: boolean;
}

// ── Consulta de radicado (POST /radicados/consulta) ──────────────────────────────────────────────────────────────

/** Consulta pública: placa + radicado, o placa + cédula (el UI envía solo uno de los dos segundos). */
export interface ConsultaRadicadoRequest {
  placa: string;
  radicado?: string;
  cedula?: string;
}

export interface MacroEstado {
  /** pendiente_validacion, en_revision_ot, subsanacion o finalizado. */
  codigo: string;
  etiqueta: string;
  indice: number;
}

/** El back envía done, current, rejected y pending; `skipped` está previsto para tipos sin validación de identidad. */
export type EstadoPasoTracking = "done" | "current" | "rejected" | "pending" | "skipped";

export interface PasoTracking {
  clave: string;
  titulo: string;
  estado: EstadoPasoTracking;
  /** ISO 8601; solo viaja si el paso ya ocurrió. */
  fecha: string | null;
}

export interface Subsanacion {
  motivo: string | null;
  accionCorregir: boolean;
}

/** Dato mínimo del trámite: nunca nombres, documentos ni correos de las partes. */
export interface EstadoRadicado {
  radicado: string;
  numeroReferencia: string | null;
  placa: string | null;
  /** Código del tipo de trámite (se traduce a su nombre con el catálogo). */
  tipoTramite: string;
  organismo: string;
  macroEstado: MacroEstado;
  mensaje: string;
  pasos: PasoTracking[];
  subsanacion: Subsanacion | null;
  /** Verdadero si quien consulta es una parte que no es el solicitante principal. */
  soloLectura: boolean;
}

// ── Sesión del trámite (POST /sesiones y /sesiones/reanudar) ─────────────────────────────────────────────────────

export interface IniciarSesionRequest {
  tipoCodigo: string;
  /** El que trajo el RUNT y está habilitado. Si no viene, el paso 1 todavía lo pide. */
  organismoId?: string;
  cedula: string;
  placa?: string;
  vin?: string;
  consentimiento: boolean;
  /** Versión del texto de consentimiento que aceptó el ciudadano. */
  consentimientoVersion: string;
}

/** El token de la sesión nunca llega al navegador: el proxy lo guarda en una cookie HttpOnly. */
export interface SesionTramite {
  solicitudId: string;
  codigoPublico: string;
  estado: string;
  tipoTramiteCodigo: string;
  expiraEn: string;
  /** Solo la trae la apertura, no la reanudación. */
  definicionVersion?: number;
}

/** Estado de la solicitud sin ningún dato personal (GET /solicitudes/{id}/estado): lo único que se sondea tras radicar. */
export interface EstadoSolicitud {
  solicitudId: string;
  codigoPublico: string;
  estado: string;
  tipoTramiteCodigo: string;
  actualizadoEn: string;
  /**
   * Número del trámite en FLIT 2 una vez creado. Hoy el BFF no lo incluye en este DTO (solo lo guarda en su espejo interno):
   * el campo es opcional y la pantalla lo muestra solo si llega.
   */
  numeroReferencia?: string | null;
}

/** Algo que falta: código estable, a qué se refiere (clave de campo, rol o documento) y en qué paso de la definición se corrige. */
export interface Pendiente {
  codigo: string;
  referencia: string | null;
  paso: string | null;
}

/** Avance de un paso de la definición, calculado por el back con la definición congelada de la solicitud. */
export interface PasoEstado {
  clave: string;
  titulo: string;
  completo: boolean;
  pendientes: Pendiente[];
}

export interface Adjunto {
  id: string;
  tipo: string;
  nombreArchivo: string;
  mimeType: string;
  tamanoBytes: number;
  sha256: string;
  creadoEn: string;
}

export interface ActorEstado {
  rol: string;
  ordinal: number;
  validacionEstado: string;
  tipoDocumento: string | null;
  numeroDocumento: string | null;
  nombre: string | null;
  correo: string | null;
  celular: string | null;
  direccion: string | null;
  ciudad?: string | null;
}

/** Qué cambió en la definición del tipo mientras el borrador estaba guardado y qué se hizo con los datos. */
export interface DefinicionCambio {
  versionAnterior: number;
  versionNueva: number;
  camposDescartados: string[];
  camposNuevos: string[];
}

/** Resultado de un requisito del diagnóstico: `estado` es cumple, falta o no_aplica. */
export interface Requisito {
  codigo: string;
  descripcion: string;
  estado: string;
}

export interface Diagnostico {
  puedeContinuar: boolean;
  requisitos: Requisito[];
}

/** Lo que el back guarda del diagnóstico en el borrador, con la fecha de la consulta (ISO 8601). */
export interface DiagnosticoGuardado extends Diagnostico {
  fecha: string;
}

/** Gravamen que consta en el RUNT para el vehículo del borrador (GET /solicitudes/{id}/vehiculo/gravamen). */
export interface GravamenRunt {
  tienePrenda: boolean;
  /** El RUNT reporta gravámenes (distinto de prenda). */
  tieneGravamenes?: boolean;
  /** Acreedor y NIT que consultó el RUNT; ya no dependen de validar la identidad. Vacíos si el RUNT no los entrega. */
  acreedor: string | null;
  nitAcreedor: string | null;
  /** Fecha de inscripción de la prenda (ISO, con o sin hora). */
  fechaInscripcion?: string | null;
  aviso: "sin_gravamen" | null;
}

/** Valores actuales del vehículo en el RUNT (GET /solicitudes/{id}/vehiculo/valores-actuales); cualquiera puede venir vacío. */
export interface ValoresActualesRunt {
  color?: string | null;
  combustible?: string | null;
  carroceria?: string | null;
}

/** Qué se hace con la prenda: registrar una nueva, levantar la que tiene el vehículo o confirmar que no hay. */
export type DecisionPrenda = "registrar" | "levantar" | "sin_prenda";

export interface DatosSolicitud {
  comercial?: { valor: number | null } | null;
  prenda?: { tiene: boolean; acreedor: string | null; nitAcreedor: string | null; entidadLevantamiento?: string | null; decision?: DecisionPrenda | null } | null;
  requisitos?: { transformaciones: string[]; observaciones: string | null } | null;
  diagnostico?: DiagnosticoGuardado | null;
}

/**
 * El borrador completo (GET /solicitudes/{id} y respuesta de cada escritura). `version` es la que hay que devolver al
 * guardar: si ya cambió, el back responde 409 `conflicto_version`.
 */
export interface Solicitud {
  solicitudId: string;
  codigoPublico: string;
  estado: string;
  tipoTramiteCodigo: string;
  definicionVersion: number;
  definicionHuella: string;
  version: number;
  organismoId: string;
  organismoNombre: string;
  placa: string | null;
  vin: string | null;
  fieldValues: Record<string, string>;
  datos: DatosSolicitud;
  actores: ActorEstado[];
  adjuntos: Adjunto[];
  pasos: PasoEstado[];
  pendientes: Pendiente[];
  completo: boolean;
  definicionCambio: DefinicionCambio | null;
}

export interface ActorRequest {
  rol: string;
  ordinal?: number;
  tipoDocumento: string;
  numeroDocumento: string;
  nombre: string;
  correo: string;
  celular?: string;
  direccion?: string;
  ciudad?: string;
}

export interface DiagnosticoRequest {
  propietario?: { tipoDocumento: string; numeroDocumento: string };
}

/** Respuesta 202 de radicar: la solicitud queda en cola (`en_cola`); FLIT 2 la crea de forma asíncrona. */
export interface ResultadoRadicar {
  solicitudId: string;
  codigoPublico: string;
  estado: string;
}

// ── Definición del tipo (GET /tipos-tramite/{code}/definicion) ───────────────────────────────────────────────────

export interface DocumentoRequerido {
  docCode: string;
  nombre: string;
  obligatorio: boolean;
  orden: number;
  instruccionCargue: string;
  condicion: string;
}

export interface CampoDefinicion {
  fieldKey: string;
  etiqueta: string;
  tipo: string;
  obligatorio: boolean;
  opciones: string[];
  validationSchema: string;
}

export interface PasoDefinicion {
  clave: string;
  titulo: string;
  sectionTypes: string[];
  campos: CampoDefinicion[];
}

export interface ActorRol {
  rol: string;
  etiqueta: string;
  min: number;
  max: number;
  biometria: boolean;
  firma: boolean;
  personaNaturalPermitida: boolean;
}

export interface FlagsTipo {
  /** Modo de entrada del vehículo (placa, VIN o ambos), tal como lo informa FLIT 2. */
  entryMode: string;
  requiereComercial: boolean;
  requierePrenda: boolean;
  permiteTransformaciones: boolean;
  permitePrendaComplementaria: boolean;
  requiereBiometria: boolean;
  requiereSolicitudPlaca: boolean;
  /** El trámite lleva una secretaría de destino (traslado de cuenta). Ausente en definiciones anteriores. */
  requiereDestino?: boolean;
  /** El organismo lo elige el operador, no el RUNT: no se compara el organismo del RUNT con los habilitados. Ausente = false. */
  organismoLoEligeOperador?: boolean;
  /** Tipos de acción única sobre la prenda (inscribir o levantar): el servidor fija la decisión y el portal no la ofrece. Ausente = se elige. */
  accionPrenda?: "registrar" | "levantar" | "" | (string & {});
}

/** Una opción de una declaración. `docCodes` son los soportes que esa opción pide (p. ej. los certificados de una causal). */
export interface OpcionDeclaracion {
  codigo: string;
  etiqueta: string;
  docCodes: string[];
  exigeSoporte: boolean;
}

/**
 * Dato propio del tipo (valor nuevo de color, nivel de blindaje, causal…) que el back describe en la definición. El portal
 * tiene un solo renderer: pinta según `control`. El valor se guarda en `fieldValues[fieldKey]`; `fieldKeysExtra` son banderas que
 * acompañan ("true" con valor, vacías sin él) y los soportes son adjuntos cuyo `tipo` es un `docCode`.
 */
export interface DeclaracionTipo {
  clave: string;
  /** `seleccion` (opciones en línea), `seleccion_catalogo` (opciones del catálogo `catalogo`) u `organismo_destino`. */
  control: "seleccion" | "seleccion_catalogo" | "organismo_destino" | (string & {});
  etiqueta: string;
  obligatoria: boolean;
  opciones: OpcionDeclaracion[];
  fieldKey: string;
  fieldKeysExtra: string[];
  docCodeSoporte: string;
  soporteObligatorio: boolean;
  /** `colores`, `combustibles`, `carrocerias` o vacío. */
  catalogo: "colores" | "combustibles" | "carrocerias" | "" | (string & {});
  /** Trámite simultáneo (código de transformación) que activa la declaración; vacío o ausente = siempre aplica. */
  activadaPor?: string;
}

/** Fila de un catálogo del vehículo (GET /catalogos/{colores|combustibles|carrocerias}). */
export interface OpcionCatalogo {
  codigo: string;
  etiqueta: string;
}

/** Organismo elegible como destino (GET /organismos-destino). */
export interface OrganismoDestino {
  id: string;
  nombre: string;
  municipio?: string;
  departamento?: string;
}

export interface DefinicionTipo {
  code: string;
  name: string;
  family: string;
  version: number;
  huella: string;
  disponible: boolean;
  motivoNoDisponible: string;
  pasos: PasoDefinicion[];
  actores: ActorRol[];
  documentos: DocumentoRequerido[];
  flags: FlagsTipo;
  /** Datos propios del tipo. Ausente en definiciones o borradores anteriores a esta versión: se toma como vacío. */
  declaraciones?: DeclaracionTipo[];
}

// ── Consultas públicas (POST /consultas/vehiculo y /consultas/persona) ───────────────────────────────────────────

export interface DocumentoConsulta {
  tipo: string;
  numero: string;
}

export interface ConsultaVehiculoRequest {
  placa?: string;
  vin?: string;
  propietario?: DocumentoConsulta;
  consentimiento: boolean;
  consentimientoVersion: string;
}

export interface ConsultaPersonaRequest {
  documento: DocumentoConsulta;
  consentimiento: boolean;
  consentimientoVersion: string;
}

export interface VehiculoMinimo {
  existe: boolean;
  placa: string | null;
  clase: string | null;
  marca: string | null;
  linea: string | null;
  modeloAno: string | null;
  tipoServicio: string | null;
  estado: string | null;
  tienePrenda: boolean;
  tieneLimitacion: boolean;
  tieneRestricciones: boolean;
  /** Organismo de tránsito que reporta el RUNT. No lo elige la persona. */
  organismo?: string | null;
}

/**
 * Consulta del vehículo dentro del trámite: los mismos atributos que muestra FLIT 2 al consultar el RUNT,
 * más el nombre y el documento del propietario, completos.
 */
export interface VehiculoDelTramite extends VehiculoMinimo {
  vin?: string | null;
  numeroChasis?: string | null;
  color?: string | null;
  combustible?: string | null;
  numeroSerie?: string | null;
  cilindraje?: string | null;
  capacidad?: string | null;
  ejes?: string | null;
  carroceria?: string | null;
  numeroMotor?: string | null;
  alto?: string | null;
  ancho?: string | null;
  largo?: string | null;
  llantas?: string | null;
  propietarioNombre?: string | null;
  propietarioDocumento?: string | null;
}

/** POST /solicitudes/{id}/consultas/persona-detalle: consulta de una persona con nombres, con la sesión de la solicitud (sin captcha). */
export interface ConsultaPersonaDetalleRequest {
  tipoDocumento: string;
  documento: string;
  /** Rol del actor dentro de la definición del trámite («comprador»). */
  rol: string;
  consentimiento: boolean;
  consentimientoVersion?: string;
}

/**
 * Prellenado del actor (RUNT conductor + multas, misma regla que FLIT 2).
 * Sin coincidencia: `existe = false` y el resto `null`. Solo vive en memoria de la pantalla.
 */
export interface PersonaDetalle {
  existe: boolean;
  nombres: string | null;
  apellidos: string | null;
  nombreCompleto: string | null;
  ciudad: string | null;
  /** Estado de licencia del RUNT (`ACTIVO`, …); null si no hay registro de licencia. */
  estadoLicencia?: string | null;
  /** `vigente` | `no_vigente` según licencia activa. */
  vigenciaLicencia?: string | null;
  /** Flag del RUNT; si es true el BFF intenta el detalle SIMIT (best-effort). */
  tieneMultasPendientes?: boolean | null;
  /** Número de paz y salvo cuando no hay multas pendientes. */
  nroPazYSalvo?: string | null;
  /** Cantidad de comparendos de la subconsulta SIMIT (puede faltar si el proveedor falló). */
  comparendos?: number | null;
}

export interface ConductorMinimo {
  existe: boolean;
  estadoLicencia: string | null;
  vigencia: string | null;
}

// ── Identidad por parte (POST/GET /solicitudes/{id}/identidad) ───────────────────────────────────────────────────

/** Estados de la validación de una parte: sin_solicitar, pendiente_envio, pendiente, aprobada, rechazada y vencida. */
export type EstadoValidacion = "sin_solicitar" | "pendiente_envio" | "pendiente" | "aprobada" | "rechazada" | "vencida" | (string & {});

/** Una parte que el tipo obliga a validar, con lo que le queda por reenviar (tope de 5 reenvíos y 60 s entre uno y otro). */
export interface ParteIdentidad {
  /** Rol de la definición. */
  parte: string;
  ordinal: number;
  estado: EstadoValidacion;
  puedeReenviar: boolean;
  reenviosRestantes: number;
  esperaSegundos: number;
}

export interface EstadoIdentidad {
  solicitudId: string;
  /** Todas las partes obligadas tienen la identidad aprobada. */
  completa: boolean;
  partes: ParteIdentidad[];
}

export interface ResultadoParte {
  parte: string;
  ordinal: number;
  estado: EstadoValidacion;
  /** HU #14237 — URL de captura (in-situ / copiar enlace). */
  capturaUrl?: string | null;
}

/** HU #14236 — borrador PN abierto desde el punto + compuerta de dueño RUNT. */
export interface AbrirActoresPunto {
  solicitudId: string;
  codigoPublico: string;
  organismoId: string;
  puedeSerRadicante: boolean;
  message?: string | null;
  estado?: string;
  tipoTramiteCodigo?: string;
  /** Roles del tipo para el punto (el radicante primero). Ausente en backends anteriores: se usa la definición del tipo. */
  roles?: { rol: string; etiqueta: string; esRadicante?: boolean; minimo?: number; maximo?: number }[];
}

/** HU #14242 — matriz documental vigente del punto (FLIT 2.0). */
export interface ItemRequisitoPunto {
  docCode: string;
  nombre: string;
  clase: "obligatorio" | "opcional" | "informativo" | string;
  orden: number;
  instruccionCargue?: string;
  condicion?: string;
}

export interface GrupoRequisitosPunto {
  parte: string | null;
  etiqueta: string;
  ordinal: number;
  items: ItemRequisitoPunto[];
}

export interface MatrizRequisitosPunto {
  tipoCodigo: string;
  organismoId: string;
  huella: string;
  version: number;
  grupos: GrupoRequisitosPunto[];
}

/** HU #14243 — gate a Pago y sugerencia de valor. */
export interface PendienteRequisitoPunto {
  codigo: string;
  /** Nombre legible (documento o dato): es lo único que se muestra al ciudadano. */
  nombre: string;
}

export interface CompletitudRequisitosPunto {
  puedeContinuarPago: boolean;
  requiereValorVenta: boolean;
  pendientes: PendienteRequisitoPunto[];
}

export interface ValorVentaSugeridoPunto {
  valorSugerido?: number | null;
  fuente: string;
}

// ── Cliente ──────────────────────────────────────────────────────────────────────────────────────────────────────

// ── Canal del punto (POST /punto/entrada, /punto/arranque, /punto/diagnostico y /punto/consultas/*) ───────────────

/** Organismo que abrió el canal. La cookie de la sesión la guarda el proxy; no viaja en este cuerpo. */
export interface EntradaPunto {
  organismoId: string;
  codigo: string;
  nombre: string;
}

export interface ArranquePuntoRequest {
  placa: string;
  documento: string;
  tipoCodigo: string;
}

/** `puedeSeguir` abre el paso de diagnóstico. El texto va en `message` (BFF) o `mensaje`. */
export interface ArranquePunto {
  puedeSeguir: boolean;
  mensaje?: string | null;
  message?: string | null;
}

export function textoArranque(resultado: ArranquePunto): string {
  return (resultado.mensaje ?? resultado.message ?? "").trim();
}

export interface DiagnosticoPuntoRequest {
  placa: string;
  documento: string;
  tipoCodigo: string;
  tipoDocumento?: string;
}

export interface ResultadoVehiculoPunto {
  existe: boolean;
  placa?: string | null;
  clase?: string | null;
  marca?: string | null;
  linea?: string | null;
  modeloAno?: string | null;
  color?: string | null;
  estado?: string | null;
}

export interface ResultadoPersonaPunto {
  existe: boolean;
  documento?: string | null;
  nombreCompleto?: string | null;
  nombres?: string | null;
  apellidos?: string | null;
  estadoLicencia?: string | null;
  vigencia?: string | null;
}

export interface MultaPunto {
  numero?: string | null;
  comparendo?: string | null;
  estado?: string | null;
  valorCop?: number | null;
  descripcion?: string | null;
}

/** El BFF del punto devuelve cuántos comparendos hay (`comparendos`), sin el detalle del infractor. */
export interface ResultadoMultasPunto {
  consultado?: boolean;
  comparendos?: number;
  existe?: boolean;
  multas?: MultaPunto[] | null;
}

// ── Paso Pago del punto (HU #14451/#14452): POST /punto/pago/{iniciar,caja,confirmar} y GET /punto/pago ─────────────
export interface LineaCobroPunto {
  codigo: string;
  nombre: string;
  subtitulo: string;
  valorCop: number;
}

export interface ParteFaltantePunto {
  parte: string;
  ordinal: number;
  estado: string;
}

export interface BloqueoPagoPunto {
  code: string;
  message: string;
}

export interface CobroCajaPunto {
  codigo: string;
  /** `vigente` o `vencido` según la hora de la consulta. */
  estado: "vigente" | "vencido";
  habilitadoEn: string;
  venceEn: string;
}

export interface PagoConfirmadoPunto {
  valorCop: number;
  medio: string;
  medioCaja?: string | null;
  pagadoEn: string;
  /** Pagado en caja y todavía no enviado al organismo (la ventana para anular sigue abierta). */
  enRegistro?: boolean;
  /** Cuándo se envía al organismo (ISO). Con ventana 0 coincide con el cobro. */
  radicaEn?: string | null;
}

export interface EstadoPagoPunto {
  solicitudId: string;
  codigoPublico: string;
  estado: string;
  puedePagar: boolean;
  motivoIdentidad?: string | null;
  identidadesPendientes: ParteFaltantePunto[];
  desglose?: LineaCobroPunto[] | null;
  totalCop?: number | null;
  bloqueo?: BloqueoPagoPunto | null;
  cobro?: CobroCajaPunto | null;
  pago?: PagoConfirmadoPunto | null;
}

export type EstadoCierrePunto = "en_registro" | "registrado" | "rechazado";

/** Cierre del canal OT: ID del trámite y dónde recogerlo (los campos nulos no viajan). */
export interface CierrePuntoRespuesta {
  estadoCierre: EstadoCierrePunto;
  codigoPublico: string;
  radicadoFlit2?: string | null;
  motivo?: string | null;
  valorCop: number;
  medio: string;
  medioCaja?: string | null;
  pagadoEn: string;
  recogeEn: { organismo: string };
  /** Nombre del tipo de trámite (de la definición congelada) y placa del vehículo. */
  tipoTramite?: string | null;
  placa?: string | null;
  /** Solo en el cierre de la sesión del trámite (no en la consulta por código). */
  resumen?: ResumenCierrePunto | null;
}

/** Resumen de la confirmación final: partes por nombre (sin documentos), condiciones, adjuntos por nombre y desglose cobrado. */
export interface ResumenCierrePunto {
  actores: { parte: string; nombre: string }[];
  valorVenta?: number | null;
  tienePrenda?: boolean | null;
  decisionPrenda?: string | null;
  documentos: { nombre: string }[];
  desglose: { nombre: string; valorCop: number }[];
  /** Verdadero si el correo de confirmación ya salió hacia quien radicó. */
  correoEnviado: boolean;
}

export interface CajaHabilitadaPunto {
  codigoCobro: string;
  habilitadoEn: string;
  venceEn: string;
  desglose: LineaCobroPunto[];
  totalCop: number;
}

export interface OpcionesCliente {
  base?: string;
  fetchImpl?: typeof fetch;
}

export interface OpcionesLlamada {
  /** Token del captcha: lo piden los endpoints públicos (X-Captcha-Token). */
  captcha?: string;
  /** Llave de idempotencia: la piden radicar, subsanar y enviar correo. */
  idempotencyKey?: string;
  /** Solo para GET /tipos-tramite y su definición: acota a lo disponible en ese organismo. */
  organismoId?: string;
  signal?: AbortSignal;
}

function consultaOrganismo(o?: OpcionesLlamada): string {
  return o?.organismoId ? `?organismoId=${encodeURIComponent(o.organismoId)}` : "";
}

export function crearCliente({ base = BASE_BFF, fetchImpl }: OpcionesCliente = {}) {
  async function solicitar<T>(metodo: string, ruta: string, cuerpo?: unknown, opciones: OpcionesLlamada = {}): Promise<T> {
    const cabeceras: Record<string, string> = { accept: "application/json" };
    // Un FormData (archivos) viaja tal cual: el navegador pone el content-type con su boundary; a mano se rompería.
    const esFormulario = typeof FormData !== "undefined" && cuerpo instanceof FormData;
    if (cuerpo !== undefined && !esFormulario) cabeceras["content-type"] = "application/json";
    if (opciones.captcha) cabeceras["x-captcha-token"] = opciones.captcha;
    if (opciones.idempotencyKey) cabeceras["idempotency-key"] = opciones.idempotencyKey;

    // Una sola petición: ante un 429 o un 503 NO se reintenta; el error trae `reintentarEnSegundos` y la pantalla espera.
    const respuesta = await (fetchImpl ?? fetch)(`${base}${ruta}`, {
      method: metodo,
      headers: cabeceras,
      body: cuerpo === undefined ? undefined : esFormulario ? (cuerpo as FormData) : JSON.stringify(cuerpo),
      credentials: "same-origin",
      cache: "no-store",
      signal: opciones.signal,
    });
    if (!respuesta.ok) throw await errorDeRespuesta(respuesta);
    return respuesta.status === 204 ? (undefined as T) : ((await respuesta.json()) as T);
  }

  /**
   * Feature B (oleada 5) — POST que devuelve un archivo (PDF) con el nombre del `Content-Disposition` o `porDefecto`.
   * Mismos errores que `solicitar` (`errorDeRespuesta`: código, estado y espera de un 429).
   */
  async function solicitarArchivo(ruta: string, cuerpo: unknown, porDefecto: string, opciones: OpcionesLlamada = {}): Promise<{ blob: Blob; filename: string }> {
    const cabeceras: Record<string, string> = { accept: "application/pdf, application/json", "content-type": "application/json" };
    if (opciones.captcha) cabeceras["x-captcha-token"] = opciones.captcha;
    const respuesta = await (fetchImpl ?? fetch)(`${base}${ruta}`, {
      method: "POST",
      headers: cabeceras,
      body: JSON.stringify(cuerpo),
      credentials: "same-origin",
      cache: "no-store",
      signal: opciones.signal,
    });
    if (!respuesta.ok) throw await errorDeRespuesta(respuesta);
    const cabecera = respuesta.headers.get("content-disposition") ?? "";
    const nombre = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cabecera)?.[1];
    let filename = porDefecto;
    if (nombre) {
      try {
        filename = decodeURIComponent(nombre);
      } catch {
        filename = nombre;
      }
    }
    return { blob: await respuesta.blob(), filename };
  }

  return {
    catalogos: {
      organismos: (o?: OpcionesLlamada) => solicitar<Organismo[]>("GET", "/organismos", undefined, o),
      tiposTramite: (o?: OpcionesLlamada) => solicitar<TipoTramite[]>("GET", `/tipos-tramite${consultaOrganismo(o)}`, undefined, o),
      definicion: (code: string, o?: OpcionesLlamada) =>
        solicitar<DefinicionTipo>("GET", `/tipos-tramite/${encodeURIComponent(code)}/definicion${consultaOrganismo(o)}`, undefined, o),
      /**
       * Catálogo del vehículo para las declaraciones del tipo: `colores`, `combustibles` o `carrocerias`. `texto` filtra en el servidor
       * (hasta 50 resultados); `solicitudId` es obligatorio en las carrocerías.
       */
      catalogoVehiculo: (nombre: string, filtro: { texto?: string; solicitudId?: string } = {}, o?: OpcionesLlamada) => {
        const consulta = new URLSearchParams();
        // Las carrocerías exigen la sesión del borrador: el servidor filtra por la clase RUNT de su vehículo.
        if (filtro.solicitudId) consulta.set("solicitudId", filtro.solicitudId);
        if (filtro.texto?.trim()) consulta.set("texto", filtro.texto.trim());
        const sufijo = consulta.size > 0 ? `?${consulta.toString()}` : "";
        return solicitar<OpcionCatalogo[]>("GET", `/catalogos/${encodeURIComponent(nombre)}${sufijo}`, undefined, o);
      },
      /** Búsqueda de la secretaría de destino por texto (traslado de cuenta): cualquier organismo operable. */
      organismosDestino: (texto: string, limite = 20, o?: OpcionesLlamada) =>
        solicitar<OrganismoDestino[]>("GET", `/organismos-destino?texto=${encodeURIComponent(texto)}&limite=${limite}`, undefined, o),
    },
    configuracion: {
      obtener: (o?: OpcionesLlamada) => solicitar<ConfiguracionPortal>("GET", "/configuracion", undefined, o),
    },
    cotizaciones: {
      cotizar: (datos: CotizacionRequest, o?: OpcionesLlamada) => solicitar<Cotizacion>("POST", "/cotizaciones", datos, o),
      /** Pide `idempotencyKey` y `captcha` en las opciones. */
      enviarCorreo: (datos: EnviarCotizacionRequest, o?: OpcionesLlamada) => solicitar<EnvioCotizacion>("POST", "/cotizaciones/enviar-correo", datos, o),
    },
    consultas: {
      vehiculo: (datos: ConsultaVehiculoRequest, o?: OpcionesLlamada) => solicitar<VehiculoMinimo>("POST", "/consultas/vehiculo", datos, o),
      /** Misma consulta, con la sesión del trámite: devuelve los atributos técnicos que FLIT 2 muestra al gestor. */
      vehiculoDelTramite: (solicitudId: string, datos: ConsultaVehiculoRequest, o?: OpcionesLlamada) =>
        solicitar<VehiculoDelTramite>("POST", `/solicitudes/${encodeURIComponent(solicitudId)}/consultas/vehiculo`, datos, o),
      persona: (datos: ConsultaPersonaRequest, o?: OpcionesLlamada) => solicitar<ConductorMinimo>("POST", "/consultas/persona", datos, o),
      /** Con la sesión de la solicitud y sin captcha: devuelve los nombres para rellenar al actor. */
      personaDetalle: (solicitudId: string, datos: ConsultaPersonaDetalleRequest, o?: OpcionesLlamada) =>
        solicitar<PersonaDetalle>("POST", `/solicitudes/${encodeURIComponent(solicitudId)}/consultas/persona-detalle`, datos, o),
    },
    radicados: {
      consultar: (datos: ConsultaRadicadoRequest, o?: OpcionesLlamada) => solicitar<EstadoRadicado>("POST", "/radicados/consulta", datos, o),
      /**
       * Feature B (oleada 5, PENDIENTE DE JULES/S1) — PDF del seguimiento de la consulta pública: POST con el MISMO cuerpo que
       * `consultar` (la placa y el radicado nunca van en la URL) y el mismo límite de intentos en el servidor.
       */
      consultaPdf: (datos: ConsultaRadicadoRequest, o?: OpcionesLlamada) =>
        solicitarArchivo("/radicados/consulta/pdf", datos, "seguimiento-radicado.pdf", o),
    },
    sesiones: {
      iniciar: (datos: IniciarSesionRequest, o?: OpcionesLlamada) => solicitar<SesionTramite>("POST", "/sesiones", datos, o),
      reanudar: (datos: { radicado: string; cedula: string }, o?: OpcionesLlamada) =>
        solicitar<SesionTramite>("POST", "/sesiones/reanudar", datos, o),
    },
    solicitudes: {
      obtener: (id: string, o?: OpcionesLlamada) => solicitar<Solicitud>("GET", `/solicitudes/${encodeURIComponent(id)}`, undefined, o),
      estado: (id: string, o?: OpcionesLlamada) => solicitar<EstadoSolicitud>("GET", `/solicitudes/${encodeURIComponent(id)}/estado`, undefined, o),
      /** Preflight de requisitos del tipo (POST /solicitudes/{id}/diagnostico): lo guarda en el borrador y devuelve los resultados. */
      diagnosticar: (id: string, datos?: DiagnosticoRequest, o?: OpcionesLlamada) =>
        solicitar<Diagnostico>("POST", `/solicitudes/${encodeURIComponent(id)}/diagnostico`, datos, o),
      /** Gravamen RUNT del vehículo del borrador, para precargar el acreedor de la prenda. 409 `vehiculo_no_definido`, 503 `proveedor_no_disponible`. */
      /** Color, combustible y carrocería que el RUNT tiene hoy para el vehículo del borrador: el nuevo valor debe ser distinto. */
      valoresActuales: (id: string, o?: OpcionesLlamada) => solicitar<ValoresActualesRunt>("GET", `/solicitudes/${encodeURIComponent(id)}/vehiculo/valores-actuales`, undefined, o),
      gravamen: (id: string, o?: OpcionesLlamada) => solicitar<GravamenRunt>("GET", `/solicitudes/${encodeURIComponent(id)}/vehiculo/gravamen`, undefined, o),
      asignarOrganismo: (id: string, datos: { organismoId: string; version: number }, o?: OpcionesLlamada) =>
        solicitar<Solicitud>("PUT", `/solicitudes/${encodeURIComponent(id)}/organismo`, datos, o),
      /** Escrituras por paso: cada una lleva la `version` leída y devuelve el borrador completo (409 `conflicto_version` si ya cambió). */
      guardarActores: (id: string, datos: { version: number; actores: ActorRequest[] }, o?: OpcionesLlamada) =>
        solicitar<Solicitud>("PATCH", `/solicitudes/${encodeURIComponent(id)}/actores`, datos, o),
      guardarCampos: (id: string, datos: { version: number; valores: Record<string, string | number | boolean | null> }, o?: OpcionesLlamada) =>
        solicitar<Solicitud>("PUT", `/solicitudes/${encodeURIComponent(id)}/campos`, datos, o),
      guardarComercial: (
        id: string,
        datos: { version: number; valorComercial?: number; prenda?: { tienePrenda: boolean; decision?: DecisionPrenda; acreedor?: string; nitAcreedor?: string; entidadLevantamiento?: string } },
        o?: OpcionesLlamada,
      ) => solicitar<Solicitud>("PUT", `/solicitudes/${encodeURIComponent(id)}/comercial`, datos, o),
      guardarRequisitos: (id: string, datos: { version: number; transformaciones?: string[]; observaciones?: string }, o?: OpcionesLlamada) =>
        solicitar<Solicitud>("PUT", `/solicitudes/${encodeURIComponent(id)}/requisitos`, datos, o),
      radicar: (id: string, idempotencyKey: string, o?: OpcionesLlamada) =>
        solicitar<ResultadoRadicar>("POST", `/solicitudes/${encodeURIComponent(id)}/radicar`, undefined, { ...o, idempotencyKey }),
      cancelar: (id: string, o?: OpcionesLlamada) => solicitar<void>("DELETE", `/solicitudes/${encodeURIComponent(id)}`, undefined, o),
    },
    adjuntos: {
      /** Sube un archivo (multipart: `archivo` y `tipo` = `docCode` del documento de la definición). Devuelve solo sus metadatos. */
      subir: (id: string, tipo: string, archivo: File, o?: OpcionesLlamada) => {
        const formulario = new FormData();
        formulario.append("tipo", tipo);
        formulario.append("archivo", archivo, archivo.name);
        return solicitar<Adjunto>("POST", `/solicitudes/${encodeURIComponent(id)}/adjuntos`, formulario, o);
      },
      eliminar: (id: string, adjuntoId: string, o?: OpcionesLlamada) =>
        solicitar<void>("DELETE", `/solicitudes/${encodeURIComponent(id)}/adjuntos/${encodeURIComponent(adjuntoId)}`, undefined, o),
    },
    punto: {
      /** Abre el canal con el código de la dirección. 422: `codigo_desconocido`, `organismo_no_operable` o `canal_apagado`. */
      entrada: (codigo: string, o?: OpcionesLlamada) => solicitar<EntradaPunto>("POST", "/punto/entrada", { codigo }, o),
      sesion: (o?: OpcionesLlamada) => solicitar<EntradaPunto>("GET", "/punto/sesion", undefined, o),
      /** Tipos que el organismo de la sesión del punto ofrece (con tarifa vigente): misma forma que GET /tipos-tramite?organismoId=. */
      tiposTramite: (o?: OpcionesLlamada) => solicitar<TipoTramite[]>("GET", "/punto/tipos-tramite", undefined, o),
      arranque: (datos: ArranquePuntoRequest, o?: OpcionesLlamada) => solicitar<ArranquePunto>("POST", "/punto/arranque", datos, o),
      /** Preflight del tipo en el punto (HU #14231/#14232). No crea solicitud. */
      diagnostico: (datos: DiagnosticoPuntoRequest, o?: OpcionesLlamada) =>
        solicitar<Diagnostico>("POST", "/punto/diagnostico", {
          placa: datos.placa,
          documento: datos.documento,
          tipoCodigo: datos.tipoCodigo,
          tipoDocumento: datos.tipoDocumento ?? "CC",
        }, o),
      /** HU #14236 — materializa borrador PN y evalúa dueño RUNT. */
      actoresAbrir: (datos: { placa: string; documento: string; tipoCodigo: string; tipoDocumento?: string }, o?: OpcionesLlamada) =>
        solicitar<AbrirActoresPunto>("POST", "/punto/actores/abrir", {
          placa: datos.placa,
          documento: datos.documento,
          tipoCodigo: datos.tipoCodigo,
          tipoDocumento: datos.tipoDocumento ?? "CC",
        }, o),
      /** HU #14237 — identidad in-situ del radicante (ficha con mismos campos del portal). */
      actoresIdentidadRadicante: (
        datos: {
          solicitudId?: string;
          parte?: string;
          ordinal?: number;
          tipoDocumento?: string;
          documento: string;
          nombre?: string;
          correo?: string;
          celular?: string;
          direccion?: string;
          ciudad?: string;
        },
        o?: OpcionesLlamada,
      ) =>
        solicitar<ResultadoParte>("POST", "/punto/actores/identidad/radicante", {
          solicitudId: datos.solicitudId,
          parte: datos.parte,
          ordinal: datos.ordinal ?? 1,
          tipoDocumento: datos.tipoDocumento ?? "CC",
          documento: datos.documento,
          nombre: datos.nombre,
          correo: datos.correo,
          celular: datos.celular,
          direccion: datos.direccion,
          ciudad: datos.ciudad,
        }, o),
      actoresIdentidadEstado: (o?: OpcionesLlamada) =>
        solicitar<EstadoIdentidad>("GET", "/punto/actores/identidad", undefined, o),
      /** HU #14237 — invita otra parte (correo + URL copiable; mismos campos de ficha del portal). */
      actoresInvitar: (
        datos: {
          parte: string;
          ordinal?: number;
          tipoDocumento?: string;
          documento: string;
          nombre?: string;
          correo: string;
          celular?: string;
          direccion?: string;
          ciudad?: string;
        },
        o?: OpcionesLlamada,
      ) =>
        solicitar<ResultadoParte>("POST", "/punto/actores/invitar", {
          parte: datos.parte,
          ordinal: datos.ordinal ?? 1,
          tipoDocumento: datos.tipoDocumento ?? "CC",
          documento: datos.documento,
          nombre: datos.nombre,
          correo: datos.correo,
          celular: datos.celular,
          direccion: datos.direccion,
          ciudad: datos.ciudad,
        }, o),
      /** HU #14242 — matriz viva FLIT 2.0 por tipo + organismo de la cookie. */
      requisitos: (tipoCodigo: string, o?: OpcionesLlamada) =>
        solicitar<MatrizRequisitosPunto>(
          "GET",
          `/punto/requisitos?tipoCodigo=${encodeURIComponent(tipoCodigo)}`,
          undefined,
          o,
        ),
      /** HU #14243 — sugerencia Fasecolda (puede venir vacía). */
      requisitosValorSugerido: (placa: string, o?: OpcionesLlamada) =>
        solicitar<ValorVentaSugeridoPunto>(
          "GET",
          `/punto/requisitos/valor-sugerido?placa=${encodeURIComponent(placa)}`,
          undefined,
          o,
        ),
      requisitosValidarArchivo: (nombreArchivo: string, tamanoBytes: number, o?: OpcionesLlamada) =>
        solicitar<{ valido: boolean; code?: string; message?: string }>(
          "POST",
          "/punto/requisitos/validar-archivo",
          { nombreArchivo, tamanoBytes },
          o,
        ),
      /** Gate a Pago: el servidor calcula desde el borrador (sesión pn_sesion + cookie del punto); solo se manda el tipo. */
      requisitosCompletitud: (datos: { tipoCodigo: string }, o?: OpcionesLlamada) =>
        solicitar<CompletitudRequisitosPunto>("POST", "/punto/requisitos/completitud", { tipoCodigo: datos.tipoCodigo }, o),
      /** Paso Pago (solo caja): iniciar es idempotente; estado se sondea; caja habilita el cobro; confirmar solo acepta total $0. */
      pago: {
        iniciar: (o?: OpcionesLlamada) => solicitar<EstadoPagoPunto>("POST", "/punto/pago/iniciar", undefined, o),
        estado: (o?: OpcionesLlamada) => solicitar<EstadoPagoPunto>("GET", "/punto/pago", undefined, o),
        caja: (o?: OpcionesLlamada) => solicitar<CajaHabilitadaPunto>("POST", "/punto/pago/caja", undefined, o),
        confirmar: (o?: OpcionesLlamada) => solicitar<EstadoPagoPunto>("POST", "/punto/pago/confirmar", undefined, o),
        /** Cierre del trámite pagado (sesión del trámite). */
        cierre: (o?: OpcionesLlamada) => solicitar<CierrePuntoRespuesta>("GET", "/punto/pago/cierre", undefined, o),
        /** Consultar del punto: por código público o radicado de FLIT 2.0, dentro del mismo organismo. */
        cierrePorCodigo: (codigo: string, o?: OpcionesLlamada) =>
          solicitar<CierrePuntoRespuesta>("GET", `/punto/pago/cierre/${encodeURIComponent(codigo)}`, undefined, o),
      },
      consultas: {
        vehiculo: (datos: { placa: string; documento: string; tipoDocumento?: string; consentimiento: boolean }, o?: OpcionesLlamada) =>
          solicitar<ResultadoVehiculoPunto>(
            "POST",
            "/punto/consultas/vehiculo",
            { placa: datos.placa, propietario: { tipo: datos.tipoDocumento ?? "CC", numero: datos.documento }, consentimiento: datos.consentimiento },
            o,
          ),
        persona: (datos: { documento: string; tipoDocumento?: string; consentimiento: boolean }, o?: OpcionesLlamada) =>
          solicitar<ResultadoPersonaPunto>(
            "POST",
            "/punto/consultas/persona",
            { documento: { tipo: datos.tipoDocumento ?? "CC", numero: datos.documento }, consentimiento: datos.consentimiento },
            o,
          ),
        multas: (datos: { placa: string; consentimiento: boolean }, o?: OpcionesLlamada) =>
          solicitar<ResultadoMultasPunto>("POST", "/punto/consultas/multas", { placa: datos.placa, consentimiento: datos.consentimiento }, o),
      },
    },
    identidad: {
      /** Estado de la validación de cada parte que el tipo obliga a validar (se sondea). */
      estado: (id: string, o?: OpcionesLlamada) => solicitar<EstadoIdentidad>("GET", `/solicitudes/${encodeURIComponent(id)}/identidad`, undefined, o),
      /** Pide la validación de la parte (rol) en la posición `ordinal`; el actor debe estar guardado. 202 = FLIT 2 sin respuesta (`pendiente_envio`). */
      solicitar: (id: string, parte: string, ordinal: number, o?: OpcionesLlamada) =>
        solicitar<ResultadoParte>("POST", `/solicitudes/${encodeURIComponent(id)}/identidad/${encodeURIComponent(parte)}`, { ordinal }, o),
      reenviar: (id: string, parte: string, ordinal: number, o?: OpcionesLlamada) =>
        solicitar<ResultadoParte>("POST", `/solicitudes/${encodeURIComponent(id)}/identidad/${encodeURIComponent(parte)}/reenviar`, { ordinal }, o),
    },
  };
}

export type ClientePortal = ReturnType<typeof crearCliente>;

/** Cliente por defecto del navegador. */
export const portal = crearCliente();
