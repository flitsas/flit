import { apiFetch } from "../api";
import type { AvisosRepositorio } from "./repositorio";
import type { PlantillaAviso } from "./tipos";
import { htmlATexto, textoAHtml } from "./texto";

/** Plantilla de core-iruc (PlantillaVista). Hay una por umbral: la pantalla muestra la del 80 %. */
interface PlantillaApi {
  umbral: number;
  asunto: string;
  cuerpo: string;
  destinatarios: string[];
  variables: string[];
  esPredeterminada: boolean;
}


const aLista = (texto: string): string[] =>
  texto
    .split(",")
    .map((c) => c.trim())
    .filter(Boolean);

/**
 * Plantilla de avisos de cupo contra GET/PUT /api/v1/iruc/avisos/plantillas/{umbral}. La copia en CC no tiene campo en el
 * backend: se envía vacía y no se muestra como guardada.
 */
export const avisos: AvisosRepositorio = {
  async obtener(umbral = 80): Promise<PlantillaAviso> {
    const p = await apiFetch<PlantillaApi>(`/avisos/plantillas/${umbral}`);
    return { destinatarios: p.destinatarios.join(", "), cc: "", asunto: p.asunto, cuerpo: htmlATexto(p.cuerpo) };
  },

  async guardar(plantilla: PlantillaAviso, umbral = 80): Promise<PlantillaAviso> {
    const p = await apiFetch<PlantillaApi>(`/avisos/plantillas/${umbral}`, {
      method: "PUT",
      body: { asunto: plantilla.asunto, cuerpo: textoAHtml(plantilla.cuerpo), destinatarios: aLista(plantilla.destinatarios) },
    });
    return { destinatarios: p.destinatarios.join(", "), cc: plantilla.cc, asunto: p.asunto, cuerpo: htmlATexto(p.cuerpo) };
  },
};
