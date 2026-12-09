'use client';

import { type ReactNode } from 'react';
import { usePathname } from 'next/navigation';
import { Shell } from '@/components/atom/Shell';
import { ToastProvider } from '@/components/admin/Toast';
import { useAccessibleModules } from '@/hooks/useAccessibleModules';
import { useAuthGate } from '@/hooks/useAuthGate';

/**
 * Track B — layout de las rutas /tramites/*. Replica el chrome de la SPA atom
 * (auth real por JWT + Shell con dock) pero como segmento de ruta propio:
 *
 * - Auth: sin sesión activa (useAuthGate), navega a /login en vez de renderizar.
 * - Dock: "Trámites" navega a /tramites; el resto vuelve a / (allí viven por
 *   setState; deep-link por módulo queda para después — fuera de alcance).
 * - Contenedor hijo: en listado y detalle el scroll vive en `main` del Shell
 *   (`[data-shell-scroll]`). En detalle (modo inmersivo) no se clipa el viewport:
 *   el contenido crece y el asistente de seguimiento es sticky flotante.
 */
export default function TramitesLayout({ children }: { children: ReactNode }) {
  const pathname = usePathname();
  const { authed, hydrated, logout } = useAuthGate();

  // Modo inmersivo: ruta /tramites/[instanceId] (2 segmentos, el 2º no es
  // "nuevo"). /tramites → 1 segmento; /tramites/nuevo/x → 3 segmentos.
  // HU #12578 — /tramites/revocatorias es un LISTADO (vista dedicada "Revocatorias"), no el wizard
  // inmersivo de un trámite puntual, aunque tenga 2 segmentos igual que /tramites/[instanceId]: se
  // excluye explícitamente para que use el mismo contenedor de listado que /tramites.
  const segments = pathname.split('/').filter(Boolean);
  const immersive =
    segments.length === 2 &&
    segments[0] === 'tramites' &&
    segments[1] !== 'nuevo' &&
    segments[1] !== 'revocatorias' &&
    segments[1] !== 'cambio-masivo-entregado';

  const { modules: accessibleModules, loading: modulesLoading } = useAccessibleModules(authed);
  const accessibleCodes = accessibleModules.map((m) => m.code);

  if (!hydrated || !authed) return null;

  return (
    // ToastProvider envuelve todas las rutas /tramites/*: el layout no se
    // desmonta al ir de /tramites/[id] → /tramites, así el toast de "enviado a
    // tránsito" sigue visible tras la redirección que dispara Finalizar.
    <ToastProvider>
    <Shell onLogout={logout} visibleModuleCodes={modulesLoading ? [] : accessibleCodes}>
      <div
        className={
          immersive
            ? 'app-bg flex min-h-full flex-col gap-3 px-6 pt-4 pb-24 text-foreground'
            : 'app-bg flex min-h-screen flex-col gap-4 px-6 pt-6 pb-10 text-foreground'
        }
      >
        {children}
      </div>
    </Shell>
    </ToastProvider>
  );
}
