import type { AvisosRepositorio } from "./repositorio";
import type { PlantillaAviso } from "./tipos";

/** Datos de muestra FICTICIOS (correos de ejemplo.com). */
export function plantillaDeMuestra(): PlantillaAviso {
  return {
    destinatarios: "operaciones@ejemplo.com",
    cc: "",
    asunto: "Aviso de cupo: {{porcentaje}}% consumido en {{compania}}",
    cuerpo: "Hola, {{compania}} ha usado {{cupo_usado}} de {{cupo_total}} consultas ({{porcentaje}}%). El ciclo cierra el {{fecha_ciclo}}.",
  };
}

export function crearAvisosDeMuestra(inicial: PlantillaAviso = plantillaDeMuestra(), retardoMs = 150): AvisosRepositorio {
  let actual = { ...inicial };
  const espera = () => new Promise<void>((r) => setTimeout(r, retardoMs));
  return {
    async obtener() {
      await espera();
      return { ...actual };
    },
    async guardar(p) {
      await espera();
      actual = { ...p };
      return { ...actual };
    },
  };
}

export const avisos: AvisosRepositorio = crearAvisosDeMuestra();
