"use client";

// Modal global de sesión expirada (HU #10172, AC2). Escucha el evento emitido por
// el cliente HTTP cuando la API responde SESSION_EXPIRED y redirige a /login
// preservando la ruta actual como returnUrl.
//
// Con la sesión de la suite (FLIT_SESSION_MODE=oidc) casi nunca es que la sesión venció: es que esta cookie quedó de
// una sesión que se cerró desde otro producto, o de otro usuario que ya no es el del hub. Entonces se pide una sesión
// nueva al hub sin mostrar nada (si el hub tiene sesión, el usuario ni lo nota); el modal queda para cuando eso ya se
// intentó hace poco y la API sigue rechazando.
//
// HU #14828: la ventana usa el componente `Modal` de @flit/ui (el de la plataforma) en vez de un diálogo a mano.
// La X y Escape llevan a iniciar sesión: es la única salida útil. El clic fuera no cierra, para no dejar la pantalla
// sin sesión por un clic accidental.
// HU #14833: el motivo IDLE (cierre por inactividad) usa el mismo Modal, sin reconexión silenciosa.
import { usePathname, useRouter } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { reauthenticate } from "@flit/auth/client";
import { clearToken, IDLE_REASON, PERMISSIONS_CHANGED_REASON, SESSION_EXPIRED_EVENT } from "@/lib/auth/session";
import { hasUnsavedWork } from "@/lib/auth/unsaved-work";
import { isOidcSession } from "@/lib/auth/session-mode";
import { buttonClass } from "@flit/ui/Button";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { Modal } from "@flit/ui/Modal";
import { useBloqueoScroll } from "@flit/ui/useBloqueoScroll";
import { debeLatir } from "@/components/session/ActividadSesion";

function esPaginaDeLogin(path: string | null): boolean {
  return path === "/login" || !!path?.startsWith("/login/") || path === "/auth/login" || !!path?.startsWith("/auth/login/");
}

export function SessionExpiredListener() {
  const [open, setOpen] = useState(false);
  const [permissionsChanged, setPermissionsChanged] = useState(false);
  // HU #14829: si al cortar había cambios sin guardar, el aviso va dentro de la ventana de permisos.
  const [lostChanges, setLostChanges] = useState(false);
  const [idle, setIdle] = useState(false);
  const [reconnecting, setReconnecting] = useState(false);
  // La persona ya eligió ir al login, o la ventana ya está abierta. Un segundo 401 no debe abrirla otra vez.
  const yendoAlLogin = useRef(false);
  const abierta = useRef(false);
  const router = useRouter();
  const pathname = usePathname();
  const pathnameRef = useRef(pathname);
  const [rutaVista, setRutaVista] = useState(pathname);
  // El Modal ya bloquea el scroll mientras está abierto. La tapa de reconexión no es un Modal.
  useBloqueoScroll(reconnecting);

  useEffect(() => {
    const handler = (event: Event) => {
      if (yendoAlLogin.current || abierta.current || esPaginaDeLogin(pathnameRef.current)) return;
      // HU #14828: el 401 trae `reason`; solo PERMISSIONS_CHANGED cambia el texto, cualquier otro valor cae al genérico.
      const reason = (event as CustomEvent<{ reason?: string } | null>).detail?.reason;
      if (reason === PERMISSIONS_CHANGED_REASON) {
        // HU #14829: se lee el estado en el momento del corte; el corte NO espera a que la persona guarde.
        setLostChanges(hasUnsavedWork());
        // Los permisos cambiaron: no hay sesión que recuperar en silencio, se muestra la ventana directamente.
        setPermissionsChanged(true);
        abierta.current = true;
        setOpen(true);
        return;
      }
      if (reason === IDLE_REASON) {
        // HU #14833: cierre por inactividad. La sesión venció en el servidor: no hay reconexión silenciosa.
        setIdle(true);
        abierta.current = true;
        setOpen(true);
        return;
      }
      if (isOidcSession() && reauthenticate()) {
        // El hub ya lleva al login. Otro 401 de la misma ráfaga no debe pintar la ventana encima.
        yendoAlLogin.current = true;
        setReconnecting(true);
        return;
      }
      abierta.current = true;
      setOpen(true);
    };
    window.addEventListener(SESSION_EXPIRED_EVENT, handler);
    return () => window.removeEventListener(SESSION_EXPIRED_EVENT, handler);
  }, []);

  // En el login la ventana ya cumplió: no tapa el formulario. Al volver a trabajar, la siguiente vencida sí avisa.
  useEffect(() => {
    pathnameRef.current = pathname;
    if (esPaginaDeLogin(pathname)) {
      yendoAlLogin.current = true;
      abierta.current = false;
      return;
    }
    if (yendoAlLogin.current && debeLatir(pathname)) {
      yendoAlLogin.current = false;
      abierta.current = false;
    }
  }, [pathname]);

  if (pathname !== rutaVista) {
    setRutaVista(pathname);
    if (esPaginaDeLogin(pathname)) {
      setOpen(false);
      setReconnecting(false);
    }
  }

  function goToLogin() {
    yendoAlLogin.current = true;
    abierta.current = false;
    setOpen(false);
    // El cierre por inactividad es del reloj del navegador: el JWT sigue en la cookie.
    // Sin borrarlo, /login ve sesión activa y el middleware devuelve al inicio.
    clearToken();
    const returnUrl = encodeURIComponent(pathname || "/");
    router.push(`/login?returnUrl=${returnUrl}`);
  }

  if (reconnecting) {
    // HU #13004 — mientras se pide la sesión nueva al hub: tapa la pantalla para que no se vean errores sueltos.
    return (
      <div
        className="fixed inset-0 z-[100] flex flex-col items-center justify-center gap-3 bg-[color:color-mix(in_srgb,var(--di-surface)_95%,transparent)] backdrop-blur-sm"
        role="status"
        aria-live="polite"
      >
        <span className="h-8 w-8 animate-spin rounded-full border-2 border-[color:var(--di-action)] border-t-transparent" aria-hidden="true" />
        <p className="text-sm font-medium text-[color:var(--di-heading)]">Reconectando tu sesión…</p>
      </div>
    );
  }

  return (
    <Modal
      open={open}
      onClose={goToLogin}
      title={idle || permissionsChanged ? "Tu sesión se cerró" : "Tu sesión expiró"}
      size="sm"
      closeOnBackdrop={false}
      footer={
        <button type="button" data-session-ended="" autoFocus onClick={goToLogin} className={buttonClass({ className: "w-full" })}>
          Iniciar sesión
        </button>
      }
    >
      {idle ? (
        <p className="text-sm text-muted-foreground">La cerramos porque llevabas un tiempo sin actividad. Inicia sesión de nuevo para continuar donde ibas.</p>
      ) : (
        <>
          <p className="text-sm text-muted-foreground">
            {permissionsChanged ? "Tus permisos cambiaron. " : ""}Por seguridad, tu sesión se cerró. Vuelve a iniciar sesión para continuar.
          </p>
          {permissionsChanged && lostChanges ? (
            <InlineAlert tone="warning" className="mt-3">
              Tenías cambios sin guardar que se perdieron. Vuelve a iniciar sesión y revisa el formulario.
            </InlineAlert>
          ) : null}
        </>
      )}
    </Modal>
  );
}
