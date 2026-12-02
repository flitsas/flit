/** Plantilla de avisos de cupo de IRUC (épica #14780, HU #14852). */
export interface PlantillaAviso {
  /** Correos separados por coma. */
  destinatarios: string;
  /** Correos en copia, separados por coma (opcional). */
  cc: string;
  asunto: string;
  cuerpo: string;
}

export const PLANTILLA_VACIA: PlantillaAviso = { destinatarios: "", cc: "", asunto: "", cuerpo: "" };

export type CampoPlantilla = keyof PlantillaAviso;
export type ErroresPlantilla = Partial<Record<CampoPlantilla, string>>;

/** Variables que el sistema sabe reemplazar. Cualquier otra se rechaza al guardar. */
export const VARIABLES_AVISO = [
  { nombre: "compania", ayuda: "Nombre de la compañía", muestra: "Compañía Demo" },
  { nombre: "servicio", ayuda: "Servicio consultado", muestra: "Consulta de ficha técnica" },
  { nombre: "porcentaje", ayuda: "Porcentaje de cupo consumido", muestra: "80" },
  { nombre: "cupo_total", ayuda: "Cupo total del ciclo", muestra: "1.000" },
  { nombre: "cupo_usado", ayuda: "Consultas usadas en el ciclo", muestra: "800" },
  { nombre: "fecha_ciclo", ayuda: "Fecha de cierre del ciclo", muestra: "30/12/2026" },
] as const;
