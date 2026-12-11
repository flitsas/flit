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

/** Los dos avisos que envía el sistema: al llegar al 80 % y cuando el cupo se agota (100 %). */
export const AVISOS = [
  { umbral: 80, titulo: "Cuando llega al 80 %", descripcion: "El cliente ya usó casi todo su cupo. Aún puede consultar." },
  { umbral: 100, titulo: "Cuando se agota (100 %)", descripcion: "El cliente ya no puede consultar hasta que recargues su cupo." },
] as const;

/**
 * Datos que el sistema reemplaza al enviar el aviso. `ayuda` va en lenguaje de administrador: el botón que los inserta
 * muestra la `etiqueta`, y el nombre técnico no se le muestra al usuario.
 */
export const VARIABLES_AVISO = [
  { nombre: "cliente", etiqueta: "Nombre del cliente", ayuda: "La compañía que consulta", muestra: "Empresa Demo S.A.S" },
  { nombre: "servicio", etiqueta: "Servicio", ayuda: "El servicio que consulta", muestra: "Consulta de ficha técnica" },
  { nombre: "porcentaje", etiqueta: "Porcentaje usado", ayuda: "Por ejemplo 80", muestra: "80" },
  { nombre: "consumido", etiqueta: "Consultas usadas", ayuda: "Consultas usadas en el cupo", muestra: "800" },
  { nombre: "cupo", etiqueta: "Cupo total", ayuda: "Consultas que incluye el cupo", muestra: "1000" },
  { nombre: "restante", etiqueta: "Consultas que quedan", ayuda: "Consultas disponibles", muestra: "200" },
  { nombre: "umbral", etiqueta: "Nivel del aviso", ayuda: "80 o 100", muestra: "80" },
] as const;
