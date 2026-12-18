import { apiFetch } from "@/lib/api";

export interface EstadoSoloFlotas { disponible: boolean; impuestoDisponible: boolean; habilitada: boolean; topeDiario: number; consumoHoy: number; vigenciaHoras: number }
export interface ResultadoConsultaExterna { consultadas: number; vigentes: number; sinPresupuesto: number; errores: number; restantes: number }
export interface EstadoWebhook { disponible: boolean; habilitado: boolean; url: string | null; tieneSecreto: boolean }
export interface GuardadoWebhook { habilitado: boolean; url: string; secreto: string | null }
export interface EntregaWebhook { id: string; avisoId: string; estado: "pendiente" | "entregado" | "fallido"; intentos: number; ultimoCodigo: number | null; creadoEn: string }

export const cargarSoloFlotas = (signal?: AbortSignal) => apiFetch<EstadoSoloFlotas>("/solo-flotas", { signal });
export const guardarSoloFlotas = (habilitada: boolean) => apiFetch<{ habilitada: boolean }>("/solo-flotas", { method: "PUT", body: { habilitada } });
export interface ResultadoImpuestoExterno { consultadas: number; vigentes: number; sinCobertura: number; noAplica: number; sinDatos: number; sinPresupuesto: number; errores: number; restantes: number }
export const consultarImpuestoExterno = () => apiFetch<ResultadoImpuestoExterno>("/flota/consultar-impuesto-externo", { method: "POST" });

export const consultarExternas = () => apiFetch<ResultadoConsultaExterna>("/flota/consultar-externas", { method: "POST" });

export const cargarWebhook = (signal?: AbortSignal) => apiFetch<EstadoWebhook>("/webhooks", { signal });
export const guardarWebhook = (habilitado: boolean, url: string, regenerarSecreto = false) =>
  apiFetch<GuardadoWebhook>("/webhooks", { method: "PUT", body: { habilitado, url, regenerarSecreto } });
export const cargarEntregas = (signal?: AbortSignal) => apiFetch<{ filas: EntregaWebhook[] }>("/webhooks/entregas", { signal });

/** Resumen en una frase de lo que dejó una consulta externa. */
export function textoResultadoExterno(r: ResultadoConsultaExterna): string {
  const partes = [`${r.consultadas} consultadas`, `${r.vigentes} ya vigentes`];
  if (r.sinPresupuesto > 0) partes.push(`${r.sinPresupuesto} sin cupo hoy`);
  if (r.errores > 0) partes.push(`${r.errores} con error`);
  if (r.restantes > 0) partes.push(`${r.restantes} por consultar (repite la acción)`);
  return partes.join(" · ");
}

/** Resumen en una frase de lo que dejó la consulta de impuesto. */
export function textoResultadoImpuesto(r: ResultadoImpuestoExterno): string {
  const partes = [`${r.consultadas} consultadas`, `${r.vigentes} ya vigentes`];
  if (r.sinCobertura > 0) partes.push(`${r.sinCobertura} en departamentos sin fuente`);
  if (r.noAplica > 0) partes.push(`${r.noAplica} de servicio público (no aplica)`);
  if (r.sinDatos > 0) partes.push(`${r.sinDatos} sin datos suficientes en el RUNT`);
  if (r.sinPresupuesto > 0) partes.push(`${r.sinPresupuesto} sin cupo hoy`);
  if (r.errores > 0) partes.push(`${r.errores} con error`);
  if (r.restantes > 0) partes.push(`${r.restantes} por consultar (repite la acción)`);
  return partes.join(" · ");
}

/** La URL que acepta el servidor: https y con nombre público; avisa antes de enviar para no esperar el error. */
export function urlWebhookValida(url: string): boolean {
  try {
    const u = new URL(url.trim());
    return u.protocol === "https:" && !u.username && !u.password && (u.hostname.includes(".") || u.hostname.includes(":")) && u.hostname !== "localhost";
  } catch {
    return false;
  }
}
