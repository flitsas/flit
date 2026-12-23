export interface DescriptorConcepto {
  titulo: string;
  queSignifica: string;
  paraQueSirve: string;
  comoFunciona: string;
  queRepresenta: string;
  comoInterpretar: string;
}

/** Diccionario centralizado de ayudas contextuales con las 5 preguntas clave (§3.3 de mejoras.md). */
export const DESCRIPTORES = {
  riesgoAlto: {
    titulo: "Riesgo Alto",
    queSignifica: "Vehículo con al menos una alerta crítica activa (documento vencido, cobro coactivo o sin conciliar).",
    paraQueSirve: "Priorizar la atención inmediata del equipo operativo o jurídico antes de multas, inmovilización o embargos.",
    comoFunciona: "Cruza en tiempo real vencimientos SOAT/RTM, comparendos en coactivo, impuestos en mora y estado de inventario.",
    queRepresenta: "El nivel de exposición operativa y patrimonial actual de la unidad.",
    comoInterpretar: "Todo vehículo en rojo requiere acción hoy. Haz clic en la placa para abrir su Ficha 360° y resolver el motivo.",
  },
  portafolioSeguridad: {
    titulo: "Portafolio de Seguridad",
    queSignifica: "Conjunto de indicadores que reflejan la salud legal, técnica y de cumplimiento de tu flota.",
    paraQueSirve: "Medir qué proporción de tus vehículos propios y administrados opera sin bloqueos legales ni mecánicos.",
    comoFunciona: "Agrupa SOAT, RTM, comparendos, impuestos, siniestralidad y mantenimientos en un mismo tablero.",
    queRepresenta: "El estado consolidado de riesgo del parque automotor de la compañía.",
    comoInterpretar: "Un portafolio sobre 90% al día indica control preventivo sano; por debajo exige plan de choque por frente.",
  },
  estadoBloqueado: {
    titulo: "Vehículo Bloqueado",
    queSignifica: "Tiene SOAT o RTM vencido, un cobro coactivo activo o figura a nombre de otro propietario en el RUNT.",
    paraQueSirve: "Detectar rápidamente qué unidades no deberían rodar o tienen exposición patrimonial inmediata.",
    comoFunciona: "Evalúa automáticamente cada placa con la fecha de corte en hora Colombia.",
    queRepresenta: "Condición crítica que impide operar sin riesgo de sanción o inmovilización.",
    comoInterpretar: "Verde (Apto) = sin bloqueos; Ámbar (Preventivo) = vence en ≤30 días o deuda ordinaria; Rojo (Bloqueado) = acción urgente.",
  },
  conciliacion: {
    titulo: "Conciliación del Inventario",
    queSignifica: "Validación entre los vehículos registrados en tu flota y su propiedad real frente a los NITs de la compañía.",
    paraQueSirve: "Evitar pagar obligaciones o asumir riesgos de vehículos ya vendidos, traspasados o dados de baja.",
    comoFunciona: "Al consultar el RUNT, compara el NIT del propietario actual contra los NITs configurados en tu compañía.",
    queRepresenta: "La diferencia entre vehículos administrados en Flota y Activos propios validados.",
    comoInterpretar: "«Otro propietario» indica que el RUNT reporta un titular diferente; concílialo como traspasado, vendido o por aclarar.",
  },
  calendario12m: {
    titulo: "Calendario Operacional 12 Meses",
    queSignifica: "Distribución mes a mes de los vencimientos de SOAT y RTM de toda tu flota durante el próximo año.",
    paraQueSirve: "Anticipar presupuesto de pólizas y agendar centros de diagnóstico sin cuellos de botella.",
    comoFunciona: "Proyecta las fechas vigentes de SOAT y RTM sobre los próximos 12 meses y marca los 2 meses de mayor carga.",
    queRepresenta: "La carga mensual de renovaciones obligatorias de la flota.",
    comoInterpretar: "Los meses marcados como «Pico» concentran la mayor carga; haz clic en cualquier mes para filtrar esas placas.",
  },
  impuestosEstado: {
    titulo: "Situación Tributaria (Impuesto Vehicular)",
    queSignifica: "Estado del impuesto departamental y sus vigencias según la última consulta registrada.",
    paraQueSirve: "Identificar placas en mora o cobro coactivo y separar vehículos de servicio público que no aplican.",
    comoFunciona: "Consulta los períodos del libro mayor de Impuestos (pagados vs. pendientes) con frecuencia optimizada anual.",
    queRepresenta: "Obligaciones tributarias departamentales pendientes o al día por placa y vigencia.",
    comoInterpretar: "«Al día» = sin deuda; «En mora» = vigencias pendientes; «Coactivo» = proceso jurídico; «No aplica» = servicio público.",
  },
  multasExposicion: {
    titulo: "Exposición en Multas (SIMIT)",
    queSignifica: "Valor total y detalle de comparendos pendientes activos asociados a las placas de tu flota.",
    paraQueSirve: "Medir el pasivo financiero actual, detectar coactivos y gestionar el recobro a locatarios o conductores.",
    comoFunciona: "Sincroniza diariamente comparendos por placa mostrando secretaría, fotomulta, modalidad y consulta en vivo.",
    queRepresenta: "Cartera de infracciones de tránsito pendientes, en reasignación, cobro fácil o saldo $0.",
    comoInterpretar: "Prioriza primero los comparendos en cobro coactivo y luego los recobrables por contrato vigente.",
  },
  recobro: {
    titulo: "Recobro al Cliente / Locatario",
    queSignifica: "Seguimiento financiero de los comparendos atribuidos a un contrato vigente en la fecha de la infracción.",
    paraQueSirve: "Controlar cuánto está por cobrar, cuánto ya se facturó al cliente y cuánto se recuperó efectivamente.",
    comoFunciona: "Cruza la fecha de imposición de cada comparendo contra los rangos de vigencia de tus contratos.",
    queRepresenta: "El ciclo de recuperación económica de multas frente a tus clientes o locatarios.",
    comoInterpretar: "«Sin contrato» significa que la placa no tenía contrato cargado para esa fecha; carga el histórico para habilitar recobro.",
  },
  rtmPrimeraRevision: {
    titulo: "Primera Revisión Técnico-Mecánica",
    queSignifica: "Por Ley 2294 de 2023, vehículos nuevos particulares realizan su primera RTM a los 5 años de matrícula; públicos y motos a los 2 años.",
    paraQueSirve: "Evitar falsas alertas de incumplimiento en vehículos nuevos que legalmente aún no requieren certificado.",
    comoFunciona: "Toma la fecha de matrícula, servicio y clase del RUNT para calcular la fecha desde la cual aplica la obligación.",
    queRepresenta: "La diferencia entre «Sin dato» (falta fecha) y «No aplica aún» (exento por norma).",
    comoInterpretar: "«No aplica aún» significa que el vehículo está exento hasta la fecha estimada y no cuenta como vencido.",
  },
  serviciosMantenimiento: {
    titulo: "Servicios de Mantenimiento",
    queSignifica: "Registro de intervenciones preventivas y correctivas ejecutadas sobre cada vehículo.",
    paraQueSirve: "Controlar costos de taller, prevenir fallas mecánicas y respaldar la hoja de vida del activo.",
    comoFunciona: "Se alimenta por registro individual o carga masiva y se suma al Costo Conocido 12 meses.",
    queRepresenta: "La inversión y frecuencia de mantenimiento por placa.",
    comoInterpretar: "Un peso alto de correctivos frente a preventivos suele indicar oportunidad de ajustar el plan de mantenimiento.",
  },
  accidentesRetardados: {
    titulo: "Siniestros, Accidentes y Retardados",
    queSignifica: "Eventos de siniestralidad reportados por aseguradora, locatario o empresa y casos con reclamación pendiente.",
    paraQueSirve: "Medir el costo neto tras indemnizaciones y hacer seguimiento a reclamaciones en trámite o rezagadas.",
    comoFunciona: "Registra tipo de siniestro, severidad, costo directo, monto indemnizado y estado de reclamación sin almacenar PII.",
    queRepresenta: "El impacto financiero y operativo de la siniestralidad en la flota.",
    comoInterpretar: "Revisa los eventos con reclamación en trámite para evitar vencimiento de plazos con aseguradoras.",
  },
  origenDatos: {
    titulo: "Resultados de Consultas y Origen del Dato",
    queSignifica: "Indica si cada información proviene de verificación automática en RUNT/fuentes o fue ingresada manualmente.",
    paraQueSirve: "Garantizar trazabilidad y confianza al auditar diferencias o presentar la Ficha 360°.",
    comoFunciona: "Cada consulta guarda fecha y compara Antes → Ahora; todo dato manual exige justificación obligatoria.",
    queRepresenta: "La frescura y procedencia exacta de los datos del vehículo.",
    comoInterpretar: "Usa «Revalidar RUNT» para actualizar en vivo y ver exactamente qué campos cambiaron.",
  },
  constanciaPdf: {
    titulo: "Constancia PMF y Ficha Ejecutiva 360° (PDF)",
    queSignifica: "Documento ejecutivo con fecha de corte que consolida el estado documental, técnico y financiero del vehículo o flota.",
    paraQueSirve: "Servir como soporte de presentación para gerencia, aseguradoras, locatarios o auditorías internas.",
    comoFunciona: "Compila los datos vigentes en plataforma con trazabilidad de origen (automático vs. manual).",
    queRepresenta: "Fotografía oficial de control interno a la hora exacta de generación.",
    comoInterpretar: "Es un documento de control interno con fecha de corte; no reemplaza certificados emitidos por organismos de tránsito.",
  },
  costo12m: {
    titulo: "Costo Conocido (Últimos 12 Meses)",
    queSignifica: "Suma de comparendos, impuestos, siniestros netos (descontando indemnizaciones) y mantenimientos del último año.",
    paraQueSirve: "Detectar los vehículos más costosos de operar y soportar decisiones de renovación o recobro.",
    comoFunciona: "Agrega los valores registrados en los últimos 365 días por placa y a nivel flota.",
    queRepresenta: "El costo operativo documentado de mantener la unidad activa.",
    comoInterpretar: "Incluye únicamente valores registrados en plataforma; si faltan mantenimientos, el costo será parcial.",
  },
} as const satisfies Record<string, DescriptorConcepto>;

export type ClaveDescriptor = keyof typeof DESCRIPTORES;
