// Épica #14492, HU #14832 (ADR-0097 B1). Detección de actividad real y latido compartido entre pestañas.
//
// Reglas:
//  - Solo cuentan clic, teclado y cambio de ruta (lo decide quien llama a `registerActivity`); el mouse solo y los
//    sondeos o llamadas de fondo nunca llegan aquí.
//  - La última actividad y el último latido viven en un almacén compartido (localStorage + evento `storage`), así
//    que entre todas las pestañas se envía como máximo 1 latido por minuto. Lo envía la pestaña que vio la actividad.
//  - Un latido que falla se reintenta como mínimo 1 min después del intento anterior (nunca en bucle).
//  - 409 SESSION_ID_UNAVAILABLE (modo legacy, sin `sid`) y 401/403 apagan el latido en esa pestaña: no se reintenta.

export const HEARTBEAT_MIN_INTERVAL_MS = 60_000;
export const ACTIVITY_AT_KEY = "flit:session:activity-at";
export const HEARTBEAT_ATTEMPT_AT_KEY = "flit:session:heartbeat-attempt-at";
export const HEARTBEAT_COVERED_KEY = "flit:session:heartbeat-covered";

/** Resultado de un envío: `retry` = red caída o 5xx; `stop` = no volver a intentar (legacy, 401, 403). */
export type HeartbeatResult = "ok" | "retry" | "stop";

// HU #14833: el aviso/cierre por inactividad no actua si el latido quedo silenciado (legacy sin `sid`, 401, 403).
let heartbeatStopped = false;
export function isHeartbeatStopped(): boolean {
  return heartbeatStopped;
}

export interface SharedStore {
  get(key: string): number;
  set(key: string, value: number): void;
  /** Avisa cuando OTRA pestaña cambia una clave. Devuelve la función para dejar de escuchar. */
  subscribe(listener: () => void): () => void;
}

export interface ActivityHeartbeatDeps {
  store: SharedStore;
  send: () => Promise<HeartbeatResult>;
  now?: () => number;
  setTimer?: (fn: () => void, ms: number) => unknown;
  clearTimer?: (handle: unknown) => void;
}

export class ActivityHeartbeat {
  private readonly store: SharedStore;
  private readonly sendFn: () => Promise<HeartbeatResult>;
  private readonly now: () => number;
  private readonly setTimer: (fn: () => void, ms: number) => unknown;
  private readonly clearTimer: (handle: unknown) => void;
  private timer: unknown = null;
  private inFlight = false;
  private stopped = false;
  private unsubscribe: (() => void) | null = null;
  /** Solo esta pestaña envía por actividad que ELLA vio; las demás solo la registran en el almacén. */
  private sawActivity = false;

  constructor(deps: ActivityHeartbeatDeps) {
    this.store = deps.store;
    this.sendFn = deps.send;
    this.now = deps.now ?? Date.now;
    this.setTimer = deps.setTimer ?? ((fn, ms) => setTimeout(fn, ms));
    this.clearTimer = deps.clearTimer ?? ((h) => clearTimeout(h as ReturnType<typeof setTimeout>));
    // Otra pestaña cambió algo (actividad o intento de latido): se reevalúa el temporizador pendiente.
    this.unsubscribe = this.store.subscribe(() => this.schedule());
    heartbeatStopped = false;
  }

  /** Clic, tecla o cambio de ruta. */
  registerActivity(): void {
    if (this.stopped) return;
    const now = this.now();
    this.store.set(ACTIVITY_AT_KEY, now);
    this.sawActivity = true;
    this.schedule();
  }

  /** Vuelve la red o la pestaña: reevalúa sin saltarse el límite de 1/min. */
  poke(): void {
    this.schedule();
  }

  dispose(): void {
    this.stopped = true;
    this.cancelTimer();
    this.unsubscribe?.();
    this.unsubscribe = null;
  }

  private pending(): boolean {
    return (
      this.sawActivity && this.store.get(ACTIVITY_AT_KEY) > this.store.get(HEARTBEAT_COVERED_KEY)
    );
  }

  /** Milisegundos que faltan para poder enviar; 0 = ya se puede. Un reloj corrido hacia atrás no bloquea. */
  private waitMs(): number {
    const elapsed = this.now() - this.store.get(HEARTBEAT_ATTEMPT_AT_KEY);
    if (elapsed < 0 || elapsed >= HEARTBEAT_MIN_INTERVAL_MS) return 0;
    return HEARTBEAT_MIN_INTERVAL_MS - elapsed;
  }

  private cancelTimer(): void {
    if (this.timer !== null) {
      this.clearTimer(this.timer);
      this.timer = null;
    }
  }

  private schedule(): void {
    if (this.stopped || this.inFlight) return;
    this.cancelTimer();
    if (!this.pending()) return;
    const wait = this.waitMs();
    if (wait === 0) {
      void this.flush();
      return;
    }
    this.timer = this.setTimer(() => {
      this.timer = null;
      this.schedule();
    }, wait);
  }

  private async flush(): Promise<void> {
    if (this.stopped || this.inFlight || !this.pending() || this.waitMs() > 0) return;
    this.inFlight = true;
    // El intento se anota ANTES de enviar: otra pestaña que evalúe ahora ya ve el cupo del minuto ocupado.
    const sentAt = this.now();
    const coveredActivity = this.store.get(ACTIVITY_AT_KEY);
    this.store.set(HEARTBEAT_ATTEMPT_AT_KEY, sentAt);
    let result: HeartbeatResult;
    try {
      result = await this.sendFn();
    } catch {
      result = "retry";
    }
    this.inFlight = false;
    if (this.stopped) return;
    if (result === "stop") {
      this.stopped = true;
      heartbeatStopped = true;
      this.cancelTimer();
      return;
    }
    if (result === "ok") this.store.set(HEARTBEAT_COVERED_KEY, coveredActivity);
    // "retry": la actividad sigue pendiente y `waitMs` obliga a esperar 1 min desde este intento.
    this.schedule();
  }
}

/** Almacén compartido sobre localStorage; el evento `storage` solo llega a las OTRAS pestañas. */
export function createLocalStorageStore(): SharedStore {
  const keys = new Set([ACTIVITY_AT_KEY, HEARTBEAT_ATTEMPT_AT_KEY, HEARTBEAT_COVERED_KEY]);
  const memory = new Map<string, number>(); // respaldo si localStorage está bloqueado
  return {
    get(key) {
      try {
        const raw = window.localStorage.getItem(key);
        const n = raw === null ? 0 : Number(raw);
        return Number.isFinite(n) ? n : 0;
      } catch {
        return memory.get(key) ?? 0;
      }
    },
    set(key, value) {
      memory.set(key, value);
      try {
        window.localStorage.setItem(key, String(value));
      } catch {
        // Almacenamiento bloqueado: se sigue con el estado de esta pestaña.
      }
    },
    subscribe(listener) {
      const handler = (e: StorageEvent) => {
        if (e.key === null || keys.has(e.key)) listener();
      };
      window.addEventListener("storage", handler);
      return () => window.removeEventListener("storage", handler);
    },
  };
}
