"use client";

import { useCallback, useMemo } from "react";
import { usePathname, useRouter } from "next/navigation";
import { signOut } from "@flit/auth/client";
import { DrFlitAssistant } from "@flit/dr-flit/assistant";
import type { DrFlitHttpClientOptions } from "@flit/dr-flit/contracts";
import { identityFromSuiteUser, type DrFlitSuiteUser } from "@flit/dr-flit/identity";
import { clearDrFlitSession } from "@flit/dr-flit/session-store";
import { useDrFlitVisibility } from "@flit/dr-flit/visibility";

/**
 * Épica #14791 (HU #14926) — único punto de montaje de DR. FLIT en esta app: va en el `overlay` del Shell. Sin manual
 * ni capacidades: aquí DR. FLIT orienta y registra casos. Solo aparece si el producto lo tiene encendido.
 */
export const DR_FLIT_PRODUCTO = "diagnostico" as const;

/** Las llamadas van al proxy `/api/v1` de esta app (la cookie de sesión pone el token del producto). */
export const DR_FLIT_HTTP: DrFlitHttpClientOptions = { baseUrl: "/api/v1" };

/** Cerrar sesión desde el menú de cuenta: primero la conversación de DR. FLIT, luego `/auth/logout` (@flit/auth). */
export function cerrarSesionConDrFlit(): void {
  clearDrFlitSession();
  signOut();
}

export function DrFlitMount({ user }: { user: DrFlitSuiteUser }) {
  const visible = useDrFlitVisibility(DR_FLIT_PRODUCTO, DR_FLIT_HTTP);
  const router = useRouter();
  const pathname = usePathname() ?? "/";
  const identity = useMemo(() => identityFromSuiteUser(DR_FLIT_PRODUCTO, user), [user]);
  const navigate = useCallback((href: string) => router.push(href), [router]);

  if (!visible) return null;
  return <DrFlitAssistant identity={identity} http={DR_FLIT_HTTP} routeScope={pathname} navigate={navigate} />;
}
