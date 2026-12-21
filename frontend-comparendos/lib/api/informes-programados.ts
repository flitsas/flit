// Informe gerencial programado por correo (Frente 6). Las cuatro llamadas llevan `?empresa=`: la del SuperAdmin es la
// elegida en el selector; la de una empresa va en null y el servidor la toma de la sesión.
import { apiFetch } from "@/lib/api";
import type { GuardarInformeProgramado, InformeProgramado } from "@/lib/informesProgramados";

const BASE = "/reportes/informes-programados";

export function listarInformesProgramados(empresa: string | null, signal?: AbortSignal): Promise<InformeProgramado[]> {
  return apiFetch<InformeProgramado[]>(BASE, { signal, query: { empresa } });
}

export function guardarInformeProgramado(entrada: GuardarInformeProgramado, empresa: string | null): Promise<InformeProgramado> {
  return apiFetch<InformeProgramado>(BASE, { method: "POST", body: entrada, query: { empresa } });
}

export function borrarInformeProgramado(id: string, empresa: string | null): Promise<void> {
  return apiFetch<void>(`${BASE}/${encodeURIComponent(id)}`, { method: "DELETE", query: { empresa } });
}

/** Manda el correo ya, con el informe de este momento. Devuelve el resultado en lenguaje de negocio. */
export function enviarAhoraInformeProgramado(id: string, empresa: string | null): Promise<{ resultado: string }> {
  return apiFetch<{ resultado: string }>(`${BASE}/${encodeURIComponent(id)}/enviar-ahora`, { method: "POST", query: { empresa } });
}
