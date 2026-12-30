// Seguimiento diario por correo (épica #15278): mismas llamadas y mismo contrato que los informes programados, en su propia ruta.
import { apiFetch } from "@/lib/api";
import type { GuardarInformeProgramado, InformeProgramado } from "@/lib/informesProgramados";

const BASE = "/admin/reportes/seguimiento/envios";

export const listarEnviosSeguimiento = (empresa: string | null, signal?: AbortSignal) => apiFetch<InformeProgramado[]>(BASE, { signal, query: { empresa } });

export const guardarEnvioSeguimiento = (entrada: GuardarInformeProgramado, empresa: string | null) =>
  apiFetch<InformeProgramado>(BASE, { method: "POST", body: entrada, query: { empresa } });

export const borrarEnvioSeguimiento = (id: string, empresa: string | null) => apiFetch<void>(`${BASE}/${encodeURIComponent(id)}`, { method: "DELETE", query: { empresa } });

export const enviarAhoraSeguimiento = (id: string, empresa: string | null) =>
  apiFetch<{ resultado: string }>(`${BASE}/${encodeURIComponent(id)}/enviar-ahora`, { method: "POST", query: { empresa } });
