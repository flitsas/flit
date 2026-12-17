/**
 * Plan Estratégico de Seguridad Vial (Res. 40595 de 2022): textos y catálogos de apoyo para la pantalla. La lista de los 24 pasos y de los
 * 13 indicadores, su nivel de aplicación y los cálculos vienen del servidor (core-flotas, Modulos/Pesv/Catalogo.cs): aquí solo van los
 * textos de cada clave. Portado de Kyverum (shared/pesv.ts).
 */

export type NivelPesv = "basico" | "estandar" | "avanzado";
export const NIVEL_PESV_TEXTO: Record<NivelPesv, string> = { basico: "Básico", estandar: "Estándar", avanzado: "Avanzado" };
export const MISIONALIDAD_TEXTO: Record<1 | 2, string> = { 1: "Misionalidad 1: transporte de personas o cosas", 2: "Misionalidad 2: otra actividad" };

export const FASE_TEXTO: Record<string, string> = { planear: "Planear", hacer: "Hacer", verificar: "Verificar", actuar: "Actuar" };
export const ESTADOS_PASO = ["pendiente", "en_curso", "cumplido", "no_aplica"] as const;
export type EstadoPaso = (typeof ESTADOS_PASO)[number];
export const ESTADO_PASO_TEXTO: Record<EstadoPaso, string> = { pendiente: "Pendiente", en_curso: "En curso", cumplido: "Cumplido", no_aplica: "No aplica" };

export const TIPOS_ACTIVIDAD = ["general", "formacion", "mantenimiento", "inspeccion", "comunicacion", "simulacro", "auditoria"] as const;
export type TipoActividad = (typeof TIPOS_ACTIVIDAD)[number];
export const TIPO_ACTIVIDAD_TEXTO: Record<TipoActividad, string> = {
  general: "General", formacion: "Formación", mantenimiento: "Mantenimiento preventivo", inspeccion: "Inspección", comunicacion: "Comunicación", simulacro: "Simulacro de emergencia", auditoria: "Auditoría",
};
export const ORIGENES_HALLAZGO = ["auditoria", "inspeccion", "siniestro", "otro"] as const;
export type OrigenHallazgo = (typeof ORIGENES_HALLAZGO)[number];
export const ORIGEN_HALLAZGO_TEXTO: Record<OrigenHallazgo, string> = { auditoria: "Auditoría", inspeccion: "Inspección", siniestro: "Investigación de siniestro", otro: "Otro" };

/** Lo que Flotas ya aporta como evidencia de cada paso, para que el líder lo cite. */
export const APORTE_DEL_SISTEMA: Partial<Record<number, string>> = {
  6: "Riesgo de cada vehículo y sus motivos en Activos.",
  13: "Siniestros registrados por placa, con nivel de pérdida y costo, en Activos.",
  16: "Vencimientos de seguro obligatorio y técnico-mecánica por vehículo en Flota.",
  17: "Hoja de vida de cada vehículo: mantenimientos, kilometraje y ficha del activo.",
  18: "Contratos por vehículo y cumplimiento por contrato.",
  19: "Auditoría de cada cambio registrada en la plataforma.",
  20: "Indicadores calculados con los datos de Flotas e infracciones por código para el literal k.",
  21: "Siniestros por nivel de pérdida, separados entre laborales y no laborales.",
};

/** Formato de un valor de indicador según su unidad. */
export function formatoIndicador(valor: number | null, unidad: string): string {
  if (valor === null) return "Sin dato";
  if (unidad === "%") return `${valor.toLocaleString("es-CO")} %`;
  if (unidad === "$") return new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(valor);
  return valor.toLocaleString("es-CO");
}

/** Periodos de una medición manual según la frecuencia del indicador. */
export function periodosDe(frecuencia: string): { valor: string; texto: string }[] {
  if (frecuencia === "anual") return [{ valor: "A", texto: "Año" }];
  if (frecuencia === "trimestral") return [1, 2, 3, 4].map((t) => ({ valor: `T${t}`, texto: `Trimestre ${t}` }));
  const meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
  return meses.map((m, i) => ({ valor: `M${String(i + 1).padStart(2, "0")}`, texto: m[0].toUpperCase() + m.slice(1) }));
}
