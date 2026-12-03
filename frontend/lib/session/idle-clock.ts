// Épica #14492, HU #14833 (ADR-0097 C). Reloj de inactividad calculado con la hora del SERVIDOR.
//
// El tiempo sin actividad se arma con `serverNow - lastActivityAt` (ambos del servidor) más lo que corrió
// `performance.now()` desde que llegó la respuesta. Nunca se usa `Date.now()` como reloj: cambiar la hora del equipo
// no mueve ni el aviso ni el cierre. `performance.now()` es monótono.
import { apiFetch } from "@/lib/api/client";

export const DEFAULT_WARN_AFTER_SEC = 3300;
export const DEFAULT_IDLE_TIMEOUT_SEC = 3600;

export interface SessionStatus {
  serverNow: string;
  lastActivityAt: string | null;
  idleTimeoutSec: number;
  warnAfterSec: number;
}

export interface IdleBase {
  /** Segundos sin actividad según el servidor en el instante de la muestra. */
  idleSecAtSample: number;
  /** `performance.now()` al recibir la respuesta. */
  perfAtSample: number;
  warnAfterSec: number;
  idleTimeoutSec: number;
}

export type IdlePhase = "active" | "warn" | "expired";

export function fetchSessionStatus(): Promise<SessionStatus> {
  return apiFetch<SessionStatus>("/api/v1/me/session/status");
}

/** Devuelve null en modo legacy (`lastActivityAt` nulo) o si las fechas no son válidas: no hay aviso ni cierre. */
export function baseFromStatus(status: SessionStatus, perfNow: number): IdleBase | null {
  if (!status.lastActivityAt) return null;
  const now = Date.parse(status.serverNow);
  const last = Date.parse(status.lastActivityAt);
  if (!Number.isFinite(now) || !Number.isFinite(last)) return null;
  let timeout = Number(status.idleTimeoutSec);
  let warn = Number(status.warnAfterSec);
  if (!Number.isFinite(timeout) || timeout <= 0) timeout = DEFAULT_IDLE_TIMEOUT_SEC;
  if (!Number.isFinite(warn) || warn <= 0 || warn >= timeout) {
    warn = timeout === DEFAULT_IDLE_TIMEOUT_SEC ? DEFAULT_WARN_AFTER_SEC : Math.floor(timeout * (55 / 60));
  }
  return {
    idleSecAtSample: Math.max(0, (now - last) / 1000),
    perfAtSample: perfNow,
    warnAfterSec: warn,
    idleTimeoutSec: timeout,
  };
}

/**
 * Segundos sin actividad ahora. `localActivityPerf` es la última actividad vista en ESTA pestaña (o avisada por otra):
 * como el latido llega al servidor con hasta 1 min de demora, se toma el menor de los dos.
 */
export function idleSeconds(base: IdleBase, localActivityPerf: number | null, perfNow: number): number {
  const fromServer = base.idleSecAtSample + Math.max(0, perfNow - base.perfAtSample) / 1000;
  if (localActivityPerf === null) return fromServer;
  return Math.min(fromServer, Math.max(0, perfNow - localActivityPerf) / 1000);
}

/** Segundos que faltan para el cierre. Nunca baja de cero y no usa la hora del equipo. */
export function segundosHastaCierre(base: IdleBase, localActivityPerf: number | null, perfNow: number): number {
  return Math.max(0, base.idleTimeoutSec - idleSeconds(base, localActivityPerf, perfNow));
}

/** Reloj `m:ss` (o `h:mm:ss` si pasa de una hora) a partir de segundos ya redondeados hacia arriba. */
export function textoReloj(segundos: number): string {
  const total = Math.max(0, segundos);
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const dos = (n: number) => String(n).padStart(2, "0");
  if (h > 0) return `${h}:${dos(m)}:${dos(s)}`;
  return `${m}:${dos(s)}`;
}

/** Lectura en palabras, para quien no ve el reloj. */
export function textoTiempoRestante(segundos: number): string {
  const total = Math.max(0, segundos);
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const parte = (n: number, uno: string, varios: string) => `${n} ${n === 1 ? uno : varios}`;
  const partes: string[] = [];
  if (h > 0) partes.push(parte(h, "hora", "horas"));
  if (m > 0) partes.push(parte(m, "minuto", "minutos"));
  if (s > 0 || partes.length === 0) partes.push(parte(s, "segundo", "segundos"));
  return partes.join(" y ");
}

export function phaseOf(idleSec: number, base: Pick<IdleBase, "warnAfterSec" | "idleTimeoutSec">): IdlePhase {
  if (idleSec >= base.idleTimeoutSec) return "expired";
  if (idleSec >= base.warnAfterSec) return "warn";
  return "active";
}

/** Marca del aviso en el DOM, para que el detector de actividad distinga su X y Escape. */
export const AVISO_ATTR = "data-idle-aviso";

/**
 * La ventana «Tu sesión se cerró» no es actividad. Si el clic mandara un latido, el 401 volvería a abrirla
 * justo cuando la persona ya eligió ir al login.
 */
export function esVentanaSesionCerrada(e: Event): boolean {
  const nodo = e.target instanceof Element ? e.target : null;
  const dialogo = nodo?.closest('[role="dialog"]');
  return !!dialogo?.querySelector("[data-session-ended]");
}

/** Cualquier clic o tecla dentro del aviso no es uso de la plataforma: no lo cierra ni reinicia el reloj. */
export function esDentroDelAviso(e: Event): boolean {
  const nodo = e.target instanceof Element ? e.target : e.target instanceof Node ? e.target.parentElement : null;
  return !!nodo?.closest('[role="dialog"]')?.querySelector(`[${AVISO_ATTR}]`);
}

/** La X, Aceptar y Escape con el aviso abierto solo lo ocultan: no cuentan como actividad. */
export function esDescarteDelAviso(e: Event): boolean {
  if (typeof document === "undefined") return false;
  if (!document.querySelector(`[${AVISO_ATTR}]`)) return false;
  if (e.type === "keydown") return (e as KeyboardEvent).key === "Escape";
  if (e.type === "click") {
    const t = e.target as Element | null;
    const boton = t?.closest?.('button[aria-label="Cerrar"], button[data-idle-descartar]');
    return !!boton && !!boton.closest('[role="dialog"]')?.querySelector(`[${AVISO_ATTR}]`);
  }
  return false;
}

function minutos(sec: number): string {
  const m = Math.max(1, Math.round(sec / 60));
  return `${m} ${m === 1 ? "minuto" : "minutos"}`;
}

export function textoAviso(base: Pick<IdleBase, "warnAfterSec" | "idleTimeoutSec">): string {
  return `Llevas ${minutos(base.warnAfterSec)} sin usar la plataforma. En ${minutos(
    base.idleTimeoutSec - base.warnAfterSec,
  )} cerraremos tu sesión. Si vuelves a usarla antes, seguirá abierta.`;
}
