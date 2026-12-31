/**
 * Plan Estratégico de Seguridad Vial (PESV): los 24 pasos y los 13 indicadores mínimos de la metodología de la
 * Resolución 40595 de 2022 del Ministerio de Transporte (anexo, capítulos I y II, Tabla 10), y el nivel que le
 * corresponde a cada organización. Textos verificados en docs/investigacion/pesv-y-flota.md, secciones 4.1 a 4.4.
 */

export type NivelPesv = "basico" | "estandar" | "avanzado";
export const NIVEL_PESV_TEXTO: Record<NivelPesv, string> = { basico: "Básico", estandar: "Estándar", avanzado: "Avanzado" };
export type Misionalidad = 1 | 2;
export const MISIONALIDAD_TEXTO: Record<Misionalidad, string> = { 1: "Misionalidad 1: transporte de personas o cosas", 2: "Misionalidad 2: otra actividad" };

/**
 * Nivel del PESV por tamaño (Res. 40595, Capítulo I): manda el mayor entre vehículos y conductores. `null` si la
 * organización no está obligada (10 vehículos o menos y un solo conductor, o menos).
 */
export function nivelPesv(misionalidad: Misionalidad, vehiculos: number, conductores: number): NivelPesv | null {
  const topes = misionalidad === 1 ? { basicoV: 11, basicoC: 2, estandar: 20, avanzado: 51 } : { basicoV: 11, basicoC: 2, estandar: 50, avanzado: 101 };
  const mayor = Math.max(vehiculos, conductores);
  if (vehiculos >= topes.avanzado || conductores >= topes.avanzado) return "avanzado";
  if (mayor >= topes.estandar) return "estandar";
  if (vehiculos >= topes.basicoV || conductores >= topes.basicoC) return "basico";
  return null;
}

export type Fase = "planear" | "hacer" | "verificar" | "actuar";
export const FASE_TEXTO: Record<Fase, string> = { planear: "Planear", hacer: "Hacer", verificar: "Verificar", actuar: "Actuar" };
const TODOS: NivelPesv[] = ["basico", "estandar", "avanzado"];
const EST_AV: NivelPesv[] = ["estandar", "avanzado"];
const AV: NivelPesv[] = ["avanzado"];
export type Paso = { n: number; nombre: string; fase: Fase; niveles: NivelPesv[] };
export const PASOS: Paso[] = [
  { n: 1, nombre: "Líder del diseño e implementación del PESV", fase: "planear", niveles: TODOS },
  { n: 2, nombre: "Comité de seguridad vial", fase: "planear", niveles: EST_AV },
  { n: 3, nombre: "Política de seguridad vial", fase: "planear", niveles: TODOS },
  { n: 4, nombre: "Liderazgo, compromiso y corresponsabilidad del nivel directivo", fase: "planear", niveles: TODOS },
  { n: 5, nombre: "Diagnóstico", fase: "planear", niveles: TODOS },
  { n: 6, nombre: "Caracterización, evaluación y control de riesgos", fase: "planear", niveles: TODOS },
  { n: 7, nombre: "Objetivos y metas", fase: "planear", niveles: TODOS },
  { n: 8, nombre: "Programas de gestión de riesgos críticos y factores de desempeño", fase: "planear", niveles: TODOS },
  { n: 9, nombre: "Plan anual de trabajo", fase: "hacer", niveles: TODOS },
  { n: 10, nombre: "Competencia y plan anual de formación", fase: "hacer", niveles: TODOS },
  { n: 11, nombre: "Responsabilidad y comportamiento seguro", fase: "hacer", niveles: AV },
  { n: 12, nombre: "Plan de preparación y respuesta ante emergencias viales", fase: "hacer", niveles: TODOS },
  { n: 13, nombre: "Investigación interna de siniestros viales", fase: "hacer", niveles: EST_AV },
  { n: 14, nombre: "Vías seguras administradas por la organización", fase: "hacer", niveles: TODOS },
  { n: 15, nombre: "Planificación de desplazamientos laborales", fase: "hacer", niveles: TODOS },
  { n: 16, nombre: "Inspección de vehículos y equipos", fase: "hacer", niveles: TODOS },
  { n: 17, nombre: "Mantenimiento y control de vehículos seguros y equipos", fase: "hacer", niveles: TODOS },
  { n: 18, nombre: "Gestión del cambio y gestión de contratistas", fase: "hacer", niveles: EST_AV },
  { n: 19, nombre: "Archivo y retención documental", fase: "hacer", niveles: EST_AV },
  { n: 20, nombre: "Indicadores y reporte de autogestión", fase: "verificar", niveles: TODOS },
  { n: 21, nombre: "Registro y análisis estadístico de siniestros viales", fase: "verificar", niveles: AV },
  { n: 22, nombre: "Auditoría anual", fase: "verificar", niveles: TODOS },
  { n: 23, nombre: "Mejora continua, acciones preventivas y correctivas", fase: "actuar", niveles: TODOS },
  { n: 24, nombre: "Mecanismos de comunicación y participación", fase: "actuar", niveles: TODOS },
];
export const pasoAplica = (paso: number, nivel: NivelPesv | null) => nivel !== null && (PASOS[paso - 1]?.niveles.includes(nivel) ?? false);
/** Lo que el sistema ya aporta como evidencia de cada paso, para que el líder lo cite. */
export const APORTE_DEL_SISTEMA: Partial<Record<number, string>> = {
  6: "Riesgo de cada vehículo y sus motivos en Activos.",
  13: "Siniestros registrados por placa, con nivel de pérdida y costo, en Activos.",
  16: "Vencimientos de seguro obligatorio y técnico-mecánica verificados cada noche en Flota.",
  17: "Hoja de vida de cada vehículo: mantenimientos, kilometraje y ficha del activo.",
  18: "Contratos por vehículo, cumplimiento por contrato y portal del locatario.",
  19: "Auditoría de cada cambio y documentos guardados en la plataforma.",
  20: "Indicadores calculados con los datos de la plataforma e infracciones por código para el literal k.",
  21: "Siniestros por nivel de pérdida, separados entre laborales y no laborales.",
};

export const ESTADOS_PASO = ["pendiente", "en_curso", "cumplido", "no_aplica"] as const;
export type EstadoPaso = (typeof ESTADOS_PASO)[number];
export const ESTADO_PASO_TEXTO: Record<EstadoPaso, string> = { pendiente: "Pendiente", en_curso: "En curso", cumplido: "Cumplido", no_aplica: "No aplica" };

export type Fuente = "sistema" | "manual";
export type Indicador = { n: number; nombre: string; formula: string; frecuencia: "trimestral" | "mensual" | "anual"; niveles: NivelPesv[]; fuente: Fuente; unidad: "%" | "tasa" | "$" | "riesgos" };
export const INDICADORES: Indicador[] = [
  { n: 1, nombre: "Tasa de siniestros viales por nivel de pérdida", formula: "Siniestros del periodo × 5.000.000 / kilómetros recorridos por la flota", frecuencia: "trimestral", niveles: TODOS, fuente: "sistema", unidad: "tasa" },
  { n: 2, nombre: "Costo de los siniestros viales por nivel de pérdida", formula: "Costos directos e indirectos de los siniestros del periodo", frecuencia: "trimestral", niveles: EST_AV, fuente: "sistema", unidad: "$" },
  { n: 3, nombre: "Riesgos identificados y gestionados", formula: "Diferencia entre el final y el inicio del año de los riesgos totales y de valoración alta", frecuencia: "anual", niveles: TODOS, fuente: "manual", unidad: "riesgos" },
  { n: 4, nombre: "Cumplimiento de metas del PESV", formula: "Metas alcanzadas / metas definidas × 100", frecuencia: "trimestral", niveles: TODOS, fuente: "sistema", unidad: "%" },
  { n: 5, nombre: "Cumplimiento del plan anual de trabajo", formula: "Actividades ejecutadas / actividades programadas a la fecha × 100", frecuencia: "trimestral", niveles: TODOS, fuente: "sistema", unidad: "%" },
  { n: 6, nombre: "Exceso de jornada laboral de conductores", formula: "Excesos de jornada diaria / días trabajados × 100", frecuencia: "mensual", niveles: TODOS, fuente: "manual", unidad: "%" },
  { n: 7, nombre: "Cobertura del programa de gestión de la velocidad", formula: "Vehículos en el programa / vehículos de desplazamiento laboral × 100", frecuencia: "mensual", niveles: EST_AV, fuente: "manual", unidad: "%" },
  { n: 8, nombre: "Excesos de velocidad en desplazamientos laborales", formula: "Desplazamientos con exceso / desplazamientos × 100", frecuencia: "mensual", niveles: AV, fuente: "manual", unidad: "%" },
  { n: 9, nombre: "Inspecciones preoperacionales", formula: "Vehículos inspeccionados / vehículos que trabajan × 100", frecuencia: "mensual", niveles: TODOS, fuente: "manual", unidad: "%" },
  { n: 10, nombre: "Cumplimiento del mantenimiento preventivo", formula: "Mantenimientos preventivos ejecutados / programados × 100", frecuencia: "trimestral", niveles: TODOS, fuente: "sistema", unidad: "%" },
  { n: 11, nombre: "Cumplimiento del plan de formación", formula: "Capacitaciones ejecutadas / programadas × 100", frecuencia: "trimestral", niveles: TODOS, fuente: "sistema", unidad: "%" },
  { n: 12, nombre: "Cobertura del plan de formación", formula: "Colaboradores capacitados / colaboradores × 100", frecuencia: "trimestral", niveles: TODOS, fuente: "manual", unidad: "%" },
  { n: 13, nombre: "No conformidades de auditoría cerradas", formula: "No conformidades cerradas / identificadas × 100", frecuencia: "anual", niveles: TODOS, fuente: "sistema", unidad: "%" },
];

/** Niveles de pérdida de la pirámide de la seguridad vial, del más grave al más leve. El hurto no es siniestro vial. */
export const NIVELES_PERDIDA = [
  { clave: "fatalidad", texto: "Con víctimas fatales" },
  { clave: "heridos_graves", texto: "Con heridos graves" },
  { clave: "heridos_leves", texto: "Con heridos leves" },
  { clave: "solo_danos", texto: "Solo daños" },
] as const;

/** Tipos de actividad del plan anual. Las de formación alimentan el indicador 11 y las de mantenimiento, el 10. */
export const TIPOS_ACTIVIDAD = ["general", "formacion", "mantenimiento", "inspeccion", "comunicacion", "simulacro", "auditoria"] as const;
export const TIPO_ACTIVIDAD_TEXTO: Record<(typeof TIPOS_ACTIVIDAD)[number], string> = {
  general: "General", formacion: "Formación", mantenimiento: "Mantenimiento preventivo", inspeccion: "Inspección", comunicacion: "Comunicación", simulacro: "Simulacro de emergencia", auditoria: "Auditoría",
};
export const ORIGENES_HALLAZGO = ["auditoria", "inspeccion", "siniestro", "otro"] as const;
export const ORIGEN_HALLAZGO_TEXTO: Record<(typeof ORIGENES_HALLAZGO)[number], string> = { auditoria: "Auditoría", inspeccion: "Inspección", siniestro: "Investigación de siniestro", otro: "Otro" };

/** Trimestre (1 a 4) de una fecha AAAA-MM-DD. */
export const trimestreDe = (fecha: string) => Math.floor((Number(fecha.slice(5, 7)) - 1) / 3) + 1;
export const porcentaje = (numerador: number, denominador: number) => (denominador > 0 ? Math.round((numerador / denominador) * 1000) / 10 : null);
/** TSV(n): siniestros × 5.000.000 / kilómetros, con dos decimales; `null` sin kilómetros. */
export const tasaSiniestros = (siniestros: number, km: number) => (km > 0 ? Math.round(((siniestros * 5_000_000) / km) * 100) / 100 : null);
