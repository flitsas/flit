export interface DescriptorConcepto {
  titulo: string;
  queSignifica: string;
  paraQueSirve: string;
  comoInterpretar: string;
}

/** Diccionario centralizado de ayudas contextuales (sin jerga técnica) para FLIT Flotas. */
export const DESCRIPTORES = {
  riesgoAlto: {
    titulo: "Riesgo Alto",
    queSignifica: "Vehículo con al menos una alerta crítica activa (documento vencido, cobro coactivo o sin conciliar en inventario).",
    paraQueSirve: "Priorizar la atención inmediata del equipo operativo o jurídico antes de multas, inmovilización o embargos.",
    comoInterpretar: "Todo vehículo en rojo requiere acción hoy. Haz clic en la placa para abrir su Ficha 360° y resolver el motivo.",
  },
  estadoBloqueado: {
    titulo: "Vehículo Bloqueado",
    queSignifica: "Tiene SOAT o RTM vencido, un cobro coactivo activo o figura a nombre de otro propietario en el RUNT.",
    paraQueSirve: "Detectar rápidamente qué unidades no deberían rodar o tienen exposición patrimonial inmediata.",
    comoInterpretar: "Verde (Apto) = sin bloqueos; Ámbar (Preventivo) = vence en ≤30 días o deuda ordinaria; Rojo (Bloqueado) = acción urgente.",
  },
  conciliacion: {
    titulo: "Conciliación del Inventario",
    queSignifica: "Validación entre los vehículos registrados en tu flota y su propiedad o tenencia real en el inventario.",
    paraQueSirve: "Evitar pagar obligaciones o asumir riesgos de vehículos ya vendidos, traspasados o dados de baja.",
    comoInterpretar: "«Otro propietario» indica que el RUNT reporta un titular diferente; concílialo como traspasado, vendido o por aclarar.",
  },
  calendario12m: {
    titulo: "Calendario Operacional 12 Meses",
    queSignifica: "Distribución mes a mes de los vencimientos de SOAT y RTM de toda tu flota durante el próximo año.",
    paraQueSirve: "Anticipar presupuesto de pólizas y agendar centros de diagnóstico sin cuellos de botella.",
    comoInterpretar: "Los meses marcados como «Pico» concentran la mayor carga; haz clic en cualquier mes para filtrar esas placas.",
  },
  impuestosEstado: {
    titulo: "Situación Tributaria (Impuesto Vehicular)",
    queSignifica: "Estado del impuesto departamental según la última consulta registrada en Impuestos o Solo Flotas.",
    paraQueSirve: "Identificar placas en mora o en cobro coactivo y separar vehículos de servicio público que no aplican.",
    comoInterpretar: "«Al día» = sin deuda; «En mora» = vigencias pendientes; «Coactivo» = proceso de cobro jurídico activo; «No aplica» = servicio público.",
  },
  multasExposicion: {
    titulo: "Exposición en Multas (SIMIT)",
    queSignifica: "Valor total y cantidad de comparendos pendientes activos asociados a las placas de tu flota.",
    paraQueSirve: "Medir el pasivo financiero actual, detectar procesos coactivos y gestionar el recobro a locatarios o conductores.",
    comoInterpretar: "Prioriza primero los comparendos en cobro coactivo (riesgo de embargo) y luego los recobrables por contrato vigente.",
  },
  recobro: {
    titulo: "Recobro al Cliente / Locatario",
    queSignifica: "Seguimiento financiero de los comparendos atribuidos a un contrato vigente en la fecha de la infracción.",
    paraQueSirve: "Controlar cuánto está por cobrar, cuánto ya se facturó al cliente y cuánto se recuperó efectivamente.",
    comoInterpretar: "«Sin contrato» significa que la placa no tenía un contrato cargado para esa fecha; carga el histórico para habilitar su recobro.",
  },
  rtmPrimeraRevision: {
    titulo: "Primera Revisión Técnico-Mecánica",
    queSignifica: "Por Ley 2294 de 2023, vehículos nuevos particulares realizan su primera RTM a los 5 años de matrícula; públicos y motos a los 2 años.",
    paraQueSirve: "Evitar falsas alertas de incumplimiento en vehículos nuevos que legalmente aún no requieren certificado.",
    comoInterpretar: "«No aplica aún» significa que el vehículo está exento por norma hasta la fecha estimada; no cuenta como vencido.",
  },
  origenDatos: {
    titulo: "Origen y Frescura del Dato",
    queSignifica: "Indica si la información del vehículo proviene de verificación automática en RUNT o fue cargada manualmente por la empresa.",
    paraQueSirve: "Garantizar trazabilidad y confianza al presentar constancias o auditar diferencias.",
    comoInterpretar: "Usa «Revalidar y comparar» para consultar el RUNT en vivo y ver exactamente qué campos cambiaron (Antes → Ahora).",
  },
  constanciaPdf: {
    titulo: "Constancia y Ficha Ejecutiva 360° (PDF)",
    queSignifica: "Documento ejecutivo con fecha de corte que consolida el estado documental, financiero y operativo del vehículo o flota.",
    paraQueSirve: "Compartir soportes claros con gerencia, aseguradoras, locatarios o auditorías internas.",
    comoInterpretar: "Es un documento informativo de control interno con trazabilidad de fuentes; no reemplaza certificados oficiales de organismos.",
  },
  costo12m: {
    titulo: "Costo Conocido (Últimos 12 Meses)",
    queSignifica: "Suma de comparendos, impuestos, siniestros netos (descontando indemnizaciones) y mantenimientos registrados en el último año.",
    paraQueSirve: "Detectar los vehículos más costosos de operar y soportar decisiones de renovación o recobro.",
    comoInterpretar: "Incluye únicamente valores registrados en la plataforma; un vehículo sin mantenimientos cargados mostrará costo parcial.",
  },
} as const satisfies Record<string, DescriptorConcepto>;

export type ClaveDescriptor = keyof typeof DESCRIPTORES;
