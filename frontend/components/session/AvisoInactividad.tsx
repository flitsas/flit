"use client";

// Épica #14492, HU #14833 (ADR-0097 C). Aviso a los 55 min y cierre a los 60 min por inactividad.
// El tiempo se calcula con la hora del servidor + performance.now() (nunca Date.now()), se recalcula al volver a la
// pestaña (visibilitychange/focus) y con cada respuesta del estado. «Aceptar» y la X ocultan el aviso; un clic
// dentro del texto o de la cuenta no lo cierra ni reinicia el reloj. Operar fuera del aviso sí lo reinicia.
// Legacy (lastActivityAt nulo) o latido silenciado: no avisa ni cierra.
import { Clock } from "lucide-react";
import { usePathname } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import { buttonClass } from "@flit/ui/Button";
import { Modal } from "@flit/ui/Modal";
import { getToken } from "@/lib/api/client";
import { cerrarSesionHub } from "@/lib/auth/cerrar-sesion";
import { emitSessionExpired, IDLE_REASON } from "@/lib/auth/session";
import { ACTIVITY_AT_KEY, isHeartbeatStopped } from "@/lib/session/activity-heartbeat";
import {
  AVISO_ATTR,
  baseFromStatus,
  esDentroDelAviso,
  esDescarteDelAviso,
  esVentanaSesionCerrada,
  fetchSessionStatus,
  idleSeconds,
  phaseOf,
  segundosHastaCierre,
  textoAviso,
  textoReloj,
  textoTiempoRestante,
  type IdleBase,
} from "@/lib/session/idle-clock";
import { debeLatir } from "./ActividadSesion";

const REFRESCO_MS = 60_000;

function CuentaRegresiva({ base, actividadLocal }: { base: IdleBase; actividadLocal: number | null }) {
  const [ahora, setAhora] = useState(() => performance.now());
  useEffect(() => {
    const id = setInterval(() => setAhora(performance.now()), 1000);
    return () => clearInterval(id);
  }, []);
  const restantes = Math.ceil(segundosHastaCierre(base, actividadLocal, ahora));
  return (
    <p className="mt-2 text-center">
      <span className="block text-xs font-medium text-muted-foreground">Tiempo restante</span>
      <span
        role="timer"
        data-testid="cuenta-regresiva"
        aria-label={`Tiempo restante para el cierre: ${textoTiempoRestante(restantes)}`}
        className="mt-1 block text-3xl font-semibold tabular-nums tracking-tight text-flit-primary"
      >
        {textoReloj(restantes)}
      </span>
    </p>
  );
}

export function AvisoInactividad() {
  const pathname = usePathname();
  const activo = debeLatir(pathname);
  const [aviso, setAviso] = useState<IdleBase | null>(null);
  const [oculto, setOculto] = useState(false);
  const [marcaActividad, setMarcaActividad] = useState<number | null>(null);
  const base = useRef<IdleBase | null>(null);
  const actividadLocal = useRef<number | null>(null);
  const [vigente, setVigente] = useState(activo);
  const cerrada = useRef(false);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const reevaluar = useRef<() => void>(() => {});

  const evaluar = useCallback(() => {
    if (timer.current) clearTimeout(timer.current);
    timer.current = null;
    const b = base.current;
    if (cerrada.current || !b || isHeartbeatStopped() || !getToken()) {
      setAviso(null);
      return;
    }
    const idle = idleSeconds(b, actividadLocal.current, performance.now());
    const fase = phaseOf(idle, b);
    if (fase === "expired") {
      // Épica #14492: a la hora se cierra la sesión del hub. /login la volvería a abrir.
      cerrada.current = true;
      setAviso(null);
      emitSessionExpired(IDLE_REASON);
      cerrarSesionHub();
      return;
    }
    setAviso(fase === "warn" ? b : null);
    const objetivo = fase === "warn" ? b.idleTimeoutSec : b.warnAfterSec;
    timer.current = setTimeout(() => reevaluar.current(), Math.max(250, (objetivo - idle) * 1000 + 50));
  }, []);

  useEffect(() => {
    reevaluar.current = evaluar;
  }, [evaluar]);

  const refrescar = useCallback(async () => {
    if (cerrada.current || !getToken() || isHeartbeatStopped()) return;
    try {
      base.current = baseFromStatus(await fetchSessionStatus(), performance.now());
    } catch {
      return; // sin respuesta: se conserva el último cálculo (un 401 ya abre la ventana de sesión expirada)
    }
    evaluar();
  }, [evaluar]);

  useEffect(() => {
    if (!activo) return;
    cerrada.current = false;
    base.current = null;
    actividadLocal.current = null;
    let vivo = true;
    const seguro = () => {
      if (vivo) void refrescar();
    };
    const marcarActividad = () => {
      if (cerrada.current) return;
      const ahora = performance.now();
      actividadLocal.current = ahora;
      setMarcaActividad(ahora);
      setOculto(false);
      evaluar();
    };
    const alOperar = (e: Event) => {
      if (esDentroDelAviso(e) || esDescarteDelAviso(e) || esVentanaSesionCerrada(e)) return;
      marcarActividad();
    };
    const alVolver = () => {
      if (document.visibilityState === "visible") {
        evaluar();
        seguro();
      }
    };
    const alStorage = (e: StorageEvent) => {
      if (e.key === ACTIVITY_AT_KEY) marcarActividad(); // actividad vista en otra pestaña
    };
    document.addEventListener("click", alOperar, true);
    document.addEventListener("keydown", alOperar, true);
    document.addEventListener("visibilitychange", alVolver);
    window.addEventListener("focus", alVolver);
    window.addEventListener("storage", alStorage);
    const intervalo = setInterval(() => {
      if (document.visibilityState === "visible") seguro();
    }, REFRESCO_MS);
    seguro();
    return () => {
      vivo = false;
      document.removeEventListener("click", alOperar, true);
      document.removeEventListener("keydown", alOperar, true);
      document.removeEventListener("visibilitychange", alVolver);
      window.removeEventListener("focus", alVolver);
      window.removeEventListener("storage", alStorage);
      clearInterval(intervalo);
      if (timer.current) clearTimeout(timer.current);
      timer.current = null;
      setAviso(null);
    };
  }, [activo, evaluar, refrescar]);

  if (activo !== vigente) {
    setVigente(activo);
    setMarcaActividad(null);
  }

  if (!activo || !aviso) return null;
  return (
    <Modal
      open={!oculto}
      onClose={() => setOculto(true)}
      title="Tu sesión se va a cerrar"
      icon={Clock}
      size="sm"
      closeOnBackdrop={false}
      bodyClassName="min-h-fit! flex-none! overflow-y-hidden!"
      footer={
        <button
          type="button"
          data-idle-descartar=""
          onClick={() => setOculto(true)}
          className={buttonClass({ className: "w-full" })}
        >
          Aceptar
        </button>
      }
    >
      <p {...{ [AVISO_ATTR]: "" }} className="text-sm text-muted-foreground">
        {textoAviso(aviso)}
      </p>
      <CuentaRegresiva base={aviso} actividadLocal={marcaActividad} />
    </Modal>
  );
}
