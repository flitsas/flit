// Contratos de la API de Comparendos (services/core-comparendos). JSON en camelCase; los enumerados llegan como texto
// con su nombre (p. ej. estadoLegal "EnTiempo").

import type { CartaDelComparendo } from "@/lib/cartasDp";

export interface Pagina<T> {
  items: T[];
  total: number;
  paginaActual: number;
  tamanoPagina: number;
}

export type EtapaSimit = "Comparendo" | "Multa" | "CobroCoactivo";
export type ListaSimit = "Comparendos" | "Multas" | "Resoluciones";

/** Frente 7: una resolución de SIMIT unida al comparendo (detalle). */
export interface ResolucionDetalle {
  numero: string;
  fecha: string | null;
  estado: string | null;
  /** «simit» o «resoluciones»: de qué consulta salió. */
  origen: string;
}

export interface FilaBandeja {
  id: string;
  numero: string;
  placa: string | null;
  nitConsultado: string | null;
  titular: string | null;
  organismoTransitoId: string | null;
  organismo: string | null;
  secretariaTexto: string | null;
  fechaImposicion: string | null;
  fechaNotificacion: string | null;
  valorTotal: number | null;
  fuente: string;
  fuentePrincipal: string | null;
  estadoLegal: string;
  diasHabilesRestantes: number | null;
  proximoAVencer: boolean;
  ventanaDescuento: string;
  finDescuentoVigente: string | null;
  estadoProceso: string;
  estadoGestion: string;
  contraventorNombre: string | null;
  estadoConsultaContraventor: string;
  ultimoAviso: string;
  ultimoHito: string;
  cambioContraventor: string;
  dpRadicado: string | null;
  dpEstado: string | null;
  dpResultado: string | null;
  plazoRespuesta: { fechaLimite: string; diasVencidos: number } | null;
  pagado: boolean;
  activo: boolean;
  motivoInactivacion: string | null;
  enCobroCoactivo: boolean;
  esFotomulta: boolean;
  /** Frente 7: en qué etapa está en SIMIT; null si la fuente no lo dice (municipal, OCR). */
  etapaSimit?: EtapaSimit | null;
  /** Frente 7: de qué lista de SIMIT vino la fila. */
  listaSimit?: ListaSimit | null;
  /** Frente 4: la acción operativa sugerida (opcional hasta que el servidor la entregue). */
  siguientePaso?: PasoSugerido;
  /** Frente 4: días hábiles que quedan del descuento vigente. */
  habilesDescuento?: number | null;
  numeroResolucion?: string | null;
  /** Frente 7: base de «Plazo legal» (yyyy-MM-dd). */
  fechaCaducidad?: string | null;
  fechaPrescripcion?: string | null;
  ultimoEventoEn: string;
  creadoEn: string;
}

export interface Contadores {
  total: number;
  proximosAVencer: number;
  sinContraventor: number;
  rechazadosOt: number;
  /** HU #13869: cuántos comparendos hay en cada estado legal con los demás filtros aplicados. */
  estadosLegales: Record<string, number>;
  /** Frente 7: cuántos comparendos hay en cada ventana de descuento (nombres del enum VentanaDescuento). */
  ventanasDescuento?: Record<string, number>;
}

export interface EmpresaResumen {
  id: string;
  nombre: string | null;
}

export interface Nit {
  id: string;
  tipoDocumento: string;
  numeroBase: string;
  digitoVerificacion: number | null;
  numero: string;
  nombreTitular: string | null;
  activo: boolean;
  creadoEn: string;
  comparendosActivos: number;
  /** HU #13712: el conductor de sus comparendos se consulta en la API de contratos. Solo lo cambia el SuperAdmin. */
  consultaContratoApi: boolean;
  /** HU #13844: lo que de verdad pasa con el conductor (integración de la empresa + consulta encendida + casilla del NIT). */
  consultaAutomatica: boolean;
}

export interface PlacaMonitoreada {
  id: string;
  placa: string;
  activo: boolean;
  origenRegistro: string;
  creadoEn: string;
  comparendosActivos: number;
}

export interface Organismo {
  id: string;
  codigo: string;
  nombre: string;
  municipio: string | null;
  departamento: string | null;
  correosRadicacion: string[];
  permiteCambioContraventor: boolean;
  activoPlataforma: boolean;
  /** La secretaría recibe derechos de petición por correo (Epic #14606, HU #14611); apagado por defecto. */
  admiteDpPorCorreo?: boolean;
}

export interface EventoTimeline {
  id: string;
  tipo: string;
  ocurridoEn: string;
  actorTipo: string;
  actorNombre: string;
  descripcion: string;
  datos: string | null;
  relacionadoTipo: string | null;
  relacionadoId: string | null;
}

export interface CambioCampo {
  canal: string;
  campo: string;
  valorAnterior: string | null;
  valorNuevo: string | null;
  aplicadoAMaestro: boolean;
  registradoEn: string;
}

export interface Contraventor {
  /** Nulos cuando lo trajo la API de contratos, que no devuelve el documento (HU #13712): «documento pendiente». */
  tipoDocumento: string | null;
  numeroDocumento: string | null;
  documentoPendiente: boolean;
  nombres: string;
  correo: string | null;
  telefono: string | null;
  direccion: string | null;
  ciudad: string | null;
  sucursal: string | null;
  tipoContrato: string | null;
  origen: string;
  creadoEn: string;
}

export interface DetalleComparendo {
  /** Frente 4: la acción operativa sugerida (opcional hasta que el servidor la entregue). */
  siguientePaso?: PasoSugerido;
  /** Frente 4: hay un correo del organismo asociado al DP que se puede confirmar. */
  correoConfirmable?: boolean;
  id: string;
  tenantId: string;
  numero: string;
  placa: string | null;
  estadoProceso: string;
  ultimoHito: string;
  situacion: {
    estadoLegal: string;
    diasHabilesRestantes: number | null;
    proximoAVencer: boolean;
    ventanaDescuento: string;
    finDescuentoVigente: string | null;
    diasHabilesDescuento: number | null;
  };
  /** Frente 7: etapa en SIMIT y sus resoluciones. */
  etapaSimit?: EtapaSimit | null;
  listaSimit?: ListaSimit | null;
  numeroResolucion?: string | null;
  resoluciones?: ResolucionDetalle[];
  plazos: { limiteGestion: string | null; limite50: string | null; limite25: string | null; caducidad: string | null; prescripcion: string | null };
  fuente: string;
  tipoIngreso: string;
  fuentePrincipal: string | null;
  vehiculo: { placa: string | null; tipoVehiculo: string | null; servicioVehiculo: string | null };
  compania: {
    nitConsultado: string | null;
    titular: string | null;
    tipoDocumentoInfractor: string | null;
    numeroDocumentoInfractor: string | null;
    nitMonitoreado: { id: string; numeroBase: string; digitoVerificacion: number | null; nombreTitular: string | null } | null;
    placaMonitoreada: string | null;
  };
  infraccion: {
    codigo: string | null;
    descripcion: string | null;
    direccion: string | null;
    fechaImposicion: string | null;
    horaImposicion: string | null;
    fechaNotificacion: string | null;
    esFotomulta: boolean | null;
  };
  organismo: { id: string; codigo: string; nombre: string; municipio: string | null; departamento: string | null; tieneCorreo: boolean } | null;
  secretariaTexto: string | null;
  valores: { valorCapital: number | null; valorAdicional: number | null; valorTotal: number | null };
  estadoFuente: string | null;
  enCobroCoactivo: boolean;
  evidencia: { archivoEvidenciaId: string | null; fotoEvidenciaUrl: string | null };
  activo: boolean;
  motivoInactivacion: string | null;
  detalleInactivacion: string | null;
  inactivadoEn: string | null;
  estadoGestion: string;
  estadoNotificacionConductor: string;
  estadoCambioContraventor: string;
  estadoConsultaContraventor: string;
  errorConsultaContraventor: string | null;
  notificadoFisicamente: boolean;
  pagado: boolean;
  tieneDp: boolean;
  gestionado: boolean;
  contraventor: Contraventor | null;
  historialContraventor: { id: string; origen: string; motivo: string | null; datosAnteriores: string | null; datosNuevos: string; actorNombre: string | null; registradoEn: string }[];
  documentos: { id: string; tipo: string; vigente: boolean; creadoEn: string; archivoId: string; nombre: string; contentType: string }[];
  solicitudesCambio: {
    id: string;
    numeroIntento: number;
    estado: string;
    causalRechazo: string | null;
    fechaRespuestaOt: string | null;
    solicitadoEn: string;
    respondidoEn: string | null;
    formatoArchivoId: string;
    soporteRespuestaArchivoId: string | null;
  }[];
  avisos: { id: string; tipo: string; disparo: string; ventana: string; porcentajeDescuento: number; correoDestino: string; registradoEn: string; comunicacionId: string }[];
  dp: {
    id: string;
    radicado: string;
    tipologia: { codigo: string; nombre: string } | null;
    estado: string;
    fechaRadicacion: string | null;
    fechaLimiteRespuestaOt: string | null;
    correosDestino: string[];
    documentoArchivoId: string;
    comunicacionId: string | null;
    respuesta: {
      sentido: string;
      origen: string | null;
      respuestaRadicadoOt: string | null;
      respuestaFecha: string | null;
      respuestaArchivoId: string | null;
      respuestaRegistradaEn: string | null;
      /** Frente 2: cuándo y por qué se confirmó un favorable automático (null mientras esté por confirmar). */
      confirmadaEn?: string | null;
      confirmacionMotivo?: string | null;
      /** Frente 2: true si lo confirmó el sistema; false si lo confirmó una persona. */
      confirmadaPorSistema?: boolean;
    } | null;
    /** Frente 2: la gestora puede registrar la respuesta del organismo (no hay respuesta o la actual es automática). */
    puedeRegistrarRespuesta?: boolean;
    /** HU #15207: la API dice si hay algo que anular (respuesta de una persona o favorable confirmado). El permiso se mira aparte. */
    puedeAnularRespuesta?: boolean;
    puedeAnularConfirmacion?: boolean;
    /** Frente 2: fecha de la última consulta exitosa a la fuente de este comparendo; null si no se sabe. */
    verificacionPagoAl?: string | null;
    /** Epic #15109: solo en «favorable por confirmar». La frecuencia de la compañía y cuántas consultas lleva a favor. */
    /** HU #15206: `sigueApareciendo` cuando alguna fuente del comparendo sigue presente (el contador queda en 0). */
    confirmacion?: { frecuencia: string | null; consultas: number; necesarias: number; detenida?: boolean; sigueApareciendo?: boolean } | null;
    /** Frente 4: valor del comparendo al radicar el DP (el ahorro cuando el favorable se confirma). */
    valorAlRadicar?: number | null;
    /** DP 2.0: la carta en la que va, sola o con otros comparendos. null = nació sin carta. */
    carta?: CartaDelComparendo | null;
  } | null;
  pago: { tipo: string; valorPagado: number; fechaPago: string; comprobanteArchivoId: string | null; origen: string; registradoEn: string; registradoPorNombre: string | null } | null;
  fuentes: { canal: string; municipioCodigo: string | null; presente: boolean; primeraVezEn: string; ultimaVezVistaEn: string; ausenteDesde: string | null }[];
  creadoEn: string;
  ultimoEventoEn: string;
}

export interface Trabajo {
  tipo: string;
  expresionCron: string;
  /** La programación en palabras («Todos los días a las 7:00»); null si no es una forma conocida. */
  programacion: string | null;
  siguiente: string | null;
  activo: boolean;
  soloDiasHabiles: boolean;
  ultimaEjecucionEn: string | null;
  ultimoResultado: string | null;
}

export interface Ciclo {
  id: string;
  canal: string;
  disparo: string;
  empresaManual: string | null;
  inicioEn: string;
  finEn: string | null;
  clavesTotal: number;
  clavesError: number;
  resultado: string;
  mensajeError: string | null;
}

export interface LogMigracion {
  id: string;
  cicloId: string;
  empresaId: string;
  empresa: string | null;
  canal: string;
  clave: string | null;
  municipio: string | null;
  inicioEn: string;
  obtenidas: number;
  nuevas: number;
  actualizadas: number;
  sinCambios: number;
  duplicadasOtraFuente: number;
  inactivadas: number;
  reactivadas: number;
  dpFavorableAutomatico: number;
  resultado: string;
  mensajeError: string | null;
  desaparicionMasivaPendiente: boolean;
  revisionAusenciasAbierta: boolean;
  ausenciasMasivasAceptadas: boolean;
  /** Comparendos retenidos en la revisión; 0 cuando ya se resolvió o esta fila no la abrió. */
  ausentes: number;
}

export interface AusenciasDeLog {
  total: number;
  /** Como máximo los primeros 50. */
  items: { numero: string; placa: string | null; valor: number | null }[];
}

export interface LogDeCiclo {
  id: string;
  empresaId: string;
  empresa: string | null;
  clave: string | null;
  municipioCodigo: string | null;
  cantidadObtenidas: number;
  cantidadNuevas: number;
  cantidadActualizadas: number;
  cantidadSinCambios: number;
  cantidadDuplicadasOtraFuente: number;
  cantidadInactivadas: number;
  cantidadReactivadas: number;
  cantidadDpFavorableAutomatico: number;
  resultado: string;
  mensajeError: string | null;
}

export interface ConsultaDeCiclo {
  id: string;
  claveConsultada: string;
  municipioCodigo: string | null;
  httpStatus: number | null;
  resultado: string;
  tipoError: string | null;
  mensajeError: string | null;
  cantidadItems: number;
  duracionMs: number;
  tieneRespuesta: boolean;
}

export interface DetalleCiclo {
  ciclo: Ciclo;
  logs: LogDeCiclo[];
  consultas: ConsultaDeCiclo[];
}

export interface ConfigAlertas {
  alertasHabilitadas: boolean;
  umbralFallosCiclo: number;
  plantillaAsunto: string;
  remitenteNombre: string;
  /** Lista interna de FLIT que recibe en copia oculta los reportes automáticos (S-61). */
  correosInternosReportes?: string[] | null;
}

export interface DestinatarioAlerta {
  id: string;
  correo: string;
  nombre: string;
  tipoAlerta: string;
  activo: boolean;
}

export interface Municipio {
  id: string;
  codigoFuente: string;
  nombre: string;
  organismoTransitoId: string | null;
  organismo: string | null;
  activo: boolean;
}

export interface AliasOt {
  id: string;
  texto: string;
  organismoTransitoId: string;
  organismo: string;
  origen: string;
}

// ── Parametrizador (HU #13473-#13475) ──────────────────────────────────────────────────────────────────────────────
/** Empresa de la plataforma con Comparendos encendido (GET /admin/empresas/plataforma). `nit` ya trae el dígito. */
export interface EmpresaPlataforma {
  id: string;
  nombre: string;
  nit: string | null;
  registrada: boolean;
}

export interface EmpresaAdmin {
  id: string;
  nombre: string;
  hasRightPetitionModule: boolean;
  hasOcrAccess: boolean;
  hasReportesModule: boolean;
  allowsContravenerChange: boolean;
  allowsContravenerConsultation: boolean;
  comparendosActivos: number;
  /** Epic GDC-3: Activa (azul), Inactiva (gris, consultas pausadas) o Pendiente (naranja) con lo que le falta. */
  estadoConfiguracion: "Activa" | "Inactiva" | "Pendiente";
  faltantes: string[];
}

export interface Copia {
  correo: string;
  tipos: string[];
}

export interface ConfiguracionEmpresa {
  empresaId: string;
  empresaNombre: string | null;
  hasRightPetitionModule: boolean;
  allowsContravenerConsultation: boolean;
  allowsContravenerChange: boolean;
  hasOcrAccess: boolean;
  hasReportesModule: boolean;
  notificationChannel: string;
  canalCorreo: string;
  remitenteNombre: string | null;
  correoRespuesta: string | null;
  cc: Copia[];
  bcc: Copia[];
  tipoIntegracionConductor: string;
  conjuntoPlantillas: string;
  requiereRepresentanteLegal: boolean;
  /** Frente 7: lectura y escritura donde hoy se editan los módulos de la empresa. Ausente hasta que el servidor lo mande. */
  consultarResoluciones?: boolean;
  destinatariosReportes: string[];
  correosAlertaOperativa: string[];
  /** Con DV («900123456-8»); sale en el membrete de los documentos ({{empresa.nit}}). */
  empresaNit: string | null;
  /** Envío automático de derechos de petición (Epic #14606): apagado por defecto; solo lo enciende el SuperAdmin. */
  dpAutomaticoActivo?: boolean;
  dpAutomaticoTopeDiario?: number;
  /** Insistir solo cuando el organismo deja vencer el plazo. Tiene su propio interruptor y comparte el tope diario. */
  dpInsistenciaAutomaticaActiva?: boolean;
}

export interface AuditoriaConfiguracion {
  id: string;
  entidad: string;
  entidadId: string;
  accion: string;
  cambios: string;
  usuarioNombre: string;
  registradoEn: string;
}

export interface Tipologia {
  id: string;
  codigo: string;
  nombre: string;
  descripcionJuridica: string;
  prefijoRadicado: string;
  estadosLegalesPermitidos: string[];
  permiteMasivo: boolean;
  plazoRespuestaOtDiasHabiles: number;
  adjuntosRequeridos: string[];
  aliasV2: string[];
  activo: boolean;
  habilitada: boolean | null;
  empresasHabilitadas: number | null;
}

export interface Representante {
  id: string;
  alcance: string;
  identificacionMonitoreadaId: string | null;
  nit: string | null;
  tipoDocumento: string;
  numeroDocumento: string;
  nombres: string;
  cargo: string | null;
  correo: string | null;
  telefono: string | null;
  direccionNotificacion: string | null;
  ciudadNotificacion: string | null;
  firmaArchivoId: string | null;
  cedulaArchivoId: string | null;
  certificadoArchivoId: string | null;
  escrituraArchivoId: string | null;
  fechaExpedicionCertificado: string | null;
  certificadoVencido: boolean;
  permisoEnvioDp: boolean;
  permisoCambioContraventor: boolean;
  activo: boolean;
}

export interface PermisoOt {
  organismoTransitoId: string;
  organismo: string;
  municipio: string | null;
  representanteLegalId: string | null;
  representante: string | null;
  permiteConsultaContraventor: boolean;
  permiteCambioContraventor: boolean;
  cambioBloqueadoGlobal: boolean;
  comparendosActivos: number;
}

// ── Plantillas y Centro de Mensajes (HU #13483, #13484) ────────────────────────────────────────────────────────────
export interface VersionResumen {
  id: string;
  numeroVersion: number;
  estado: string;
  notaCambio: string | null;
  creadoEn: string;
  publicadaEn: string | null;
}

export interface PlantillaResumen {
  id: string;
  conjunto: string;
  tipo: string;
  tipologiaId: string | null;
  tipologia: string | null;
  nombre: string;
  activo: boolean;
  publicada: VersionResumen | null;
}

export interface PlantillaDetalle {
  id: string;
  conjunto: string;
  tipo: string;
  tipologiaId: string | null;
  nombre: string;
  versionPublicadaId: string | null;
  versiones: VersionResumen[];
}

export interface VersionPlantilla {
  id: string;
  plantillaId: string;
  numeroVersion: number;
  estado: string;
  asunto: string | null;
  cuerpoHtml: string;
  variablesUsadas: string[];
  notaCambio: string | null;
  publicadaEn: string | null;
  /** Cuándo un abogado aprobó el texto de esta versión (Epic #14606); null si nadie lo aprobó. */
  revisadaJuridicamenteEn?: string | null;
  /** Quién aprobó el texto (nombre o correo) y la nota que dejó (Epic #14606, HU #14616). */
  revisadaPor?: string | null;
  notaRevisionJuridica?: string | null;
}

export interface VariablePlantilla {
  nombre: string;
  grupo: string;
  descripcion: string;
  ejemplo: string;
  esHtml: boolean;
}

export interface MensajeFila {
  id: string;
  empresaId: string | null;
  comparendoId: string | null;
  comparendo: string | null;
  tipo: string;
  canal: string;
  canalCorreo: string | null;
  remitente: string | null;
  destinatarios: string;
  asunto: string;
  estado: string;
  reintentos: number;
  abiertoEn: string | null;
  aperturas: number;
  desviado: boolean;
  creadoEn: string;
  enviadoEn: string | null;
  motivoFallo: string | null;
}

export interface MensajeDetalle {
  id: string;
  empresaId: string | null;
  comparendoId: string | null;
  tipo: string;
  canal: string;
  canalCorreo: string | null;
  remitenteNombre: string | null;
  destinatarios: string;
  asunto: string;
  html: string | null;
  estado: string;
  cantidadReintentos: number;
  proximoIntentoEn: string | null;
  resultadoPlataforma: string | null;
  entregaIdPlataforma: string | null;
  motivoFallo: string | null;
  desviado: boolean;
  abiertoEn: string | null;
  aperturas: number;
  avisoApertura: string;
  creadoEn: string;
  enviadoEn: string | null;
  plantilla: { plantillaId: string; numeroVersion: number } | null;
  plantillaClave: string;
  adjuntos: { archivoId: string; nombre: string; contentType: string; tamanoBytes: number }[];
  intentos: { numero: number; resultadoPlataforma: string | null; mensaje: string | null; duracionMs: number; intentadoEn: string }[];
  /** Falló y quien lo mira puede volver a enviarlo. */
  puedeReintentar: boolean;
}

/**
 * Frente 4: la única acción operativa sugerida para un comparendo (la calcula el servidor; ver
 * services/core-comparendos/src/Flit.Comparendos.Domain/Operacion/SiguientePaso.cs). Nunca es consejo legal.
 */
export type CodigoSiguientePaso =
  | "SinAccionesCerrado"
  | "RevisarRespuestaCorreo"
  | "ReintentarEnvioDp"
  | "ConfirmarFavorable"
  | "RevisarRechazoCambio"
  | "AsignarConductorDescuento"
  | "SolicitarCambioDescuento"
  | "AsignarConductor"
  | "EnviarAviso"
  | "OrganismoSinResponder"
  | "CobroCoactivo"
  | "SinPendientes";

export type SeccionPaso = "Ninguna" | "Dp" | "Contraventor" | "Pago" | "Aviso";
export type UrgenciaPaso = "AlDia" | "Revisar" | "Pronto" | "Urgente";

export interface PasoSugerido {
  codigo: CodigoSiguientePaso;
  texto: string;
  seccion: SeccionPaso;
  urgencia: UrgenciaPaso;
  dias: number | null;
  fecha: string | null;
  /** Epic #15109: aviso de plazo vencido cuando otra acción tiene más prioridad. */
  ademas?: string | null;
}
