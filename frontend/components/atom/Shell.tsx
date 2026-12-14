"use client";

import { ReactNode, useEffect, useMemo, useState } from "react";
import { FLIT_PRIVACY_POLICY_URL } from "@/lib/brand/types";
import * as nextNavigation from "next/navigation";
import { usePathname } from "next/navigation";
import { SuiteShell, type SuiteApp } from "@flit/shell/SuiteShell";
import { useSuiteTheme } from "@flit/shell/theme";
import {
  canDescargarConsolidadosMasivo,
  decodeJwtPayload,
  isAdminCompany,
  isGroupParent,
  isOtAdmin,
  isOtUser,
  isSoloCaja,
  isSuperAdmin,
  TOKEN_STORAGE_KEY,
} from "@/lib/auth/jwt";
import { apiFetch } from "@/lib/api/client";
import { getDrFlitUiVisibility } from "@/lib/api/admin-plataforma-dr-flit";
import { fetchOtProfile } from "@/lib/api/admin-ot";
import { SEGMENTO_ORGANISMO_PROPIO, extractTransitOfficeIdFromPath, resolveOtTransitOfficeId } from "@/components/admin/transit-offices/ot-nav";
import { DrFlitAssistant, DR_FLIT_UI_ENABLED } from "@/components/dr-flit";
import { LoteDescargaTracker, LoteDescargaTrackerProvider } from "@/components/shared/LoteDescargaTracker";
import { CargaDocumentosTracker, CargaDocumentosTrackerProvider } from "@/components/shared/CargaDocumentosTracker";
import { canCargarDocumentosMasivo } from "@/lib/tramites/carga-documentos/permisos";
import { tramitesNav } from "./dock/tramitesNav";
import { ACCIONES_BUSCADOR, PLACA_BUSCADOR } from "@/components/inicio/destinos";

export type ModuleId =
  | "dashboard"
  | "tramites"
  | "reportes"
  | "validaciones"
  | "historial-placa"
  | "usuarios"
  | "ayuda"
  | "rbac"
  | "auditoria"
  | "log-qx"
  | "ict-logs"
  | "ict-reportes"
  | "ict-trazabilidad";

/** Productos del usuario por el cliente de la API (Bearer con la sesión antigua; BFF con la de @flit/auth). */
const loadApps = (signal: AbortSignal) => apiFetch<SuiteApp[]>("/api/v1/platform/me/apps", { signal });

function useCurrentUser() {
  const [user] = useState(() => {
    if (typeof window === "undefined") return null;
    const token = window.localStorage.getItem(TOKEN_STORAGE_KEY);
    const payload = decodeJwtPayload(token);
    if (!payload) return null;
    // HU #10506 (multi-rol): con 2+ roles, el backend serializa role_code/role como
    // ARRAY (colapso de claims .NET), no como string — por eso la fuente confiable es
    // siempre el claim `roles` (array explícito de {id, code}), con role_code/role como
    // fallback solo cuando de verdad vienen como string (usuario con un único rol).
    const roleCodes = Array.isArray(payload.roles)
      ? payload.roles
          .map((r) => r?.code)
          .filter((c): c is string => typeof c === "string")
      : [];
    if (roleCodes.length === 0) {
      if (typeof payload.role_code === "string") roleCodes.push(payload.role_code);
      else if (typeof payload.role === "string") roleCodes.push(payload.role);
    }
    return {
      displayName: (payload.display_name as string | undefined) ?? null,
      email: (payload.email as string | undefined) ?? "",
      roles: roleCodes,
      // El token compara permisos sin mayúsculas (`hasPermission`); el catálogo los declara en minúscula.
      permissions: Array.isArray(payload.permissions)
        ? payload.permissions.filter((p): p is string => typeof p === "string").map((p) => p.toLowerCase())
        : [],
      tenantName: payload.tenant_name ?? null,
      isSuperAdmin: isSuperAdmin(payload),
      isAdminCompany: isAdminCompany(payload),
      isGroupParent: isGroupParent(payload),
      isOtAdmin: isOtAdmin(payload),
      // Cualquier rol de un tenant OT (no solo ot_admin) opera la superficie del organismo.
      isOtUser: isOtUser(payload),
      // Su único rol es `ot_caja`: solo ve Portal Persona Natural → Caja y la API le niega el perfil del organismo.
      isSoloCaja: isSoloCaja(payload),
      tenantId: (payload.tenant_id as string) ?? null,
      // HU #13382 — el seguimiento del lote de descarga masiva solo se monta con el permiso (sin polling inútil).
      puedeDescargaMasiva: canDescargarConsolidadosMasivo(payload),
      // Épica #14676 (HU 5.4) — la tarjeta de la carga de documentos solo se monta con el permiso (sin consultas inútiles).
      // HU #15067 — el OT sigue la carga de licencias (tarjeta, revisión, resultado) aunque no tenga `tramites.create`.
      puedeCargarDocumentos: canCargarDocumentosMasivo(payload) || isOtUser(payload),
    };
  });
  return user;
}

/**
 * `useSearchParams` tolerante: algunas pruebas sustituyen `next/navigation` por un doble sin esa función (el acceso al export
 * lanza), y entonces la consulta se toma como vacía.
 */
const useQueryActual: () => { toString(): string } | null = (() => {
  try {
    return nextNavigation.useSearchParams;
  } catch {
    return () => null;
  }
})();

/** Organismo del usuario OT: el de la ruta, el recordado en la sesión o el de su perfil. */
function useOtTransitOfficeId(enabled: boolean, pathname: string, soloCajaTenantId: string | null): string | null {
  const fromPath = enabled ? extractTransitOfficeIdFromPath(pathname) : null;
  const [resolved, setResolved] = useState<string | null>(null);
  useEffect(() => {
    // La persona de caja no puede pedir el perfil del organismo (403 `caja_sin_acceso`): su organismo es el de su token.
    if (!enabled || fromPath || soloCajaTenantId) return;
    let alive = true;
    resolveOtTransitOfficeId(async () => (await fetchOtProfile()).transitOfficeId)
      .then((id) => alive && setResolved(id))
      .catch(() => undefined);
    return () => {
      alive = false;
    };
  }, [enabled, fromPath, soloCajaTenantId]);
  return soloCajaTenantId ?? fromPath ?? resolved;
}

/**
 * Barra de Trámites (B-13): la barra común de la suite (`@flit/shell`) con el catálogo de Trámites. Aquí queda solo lo
 * propio del producto: quién es el usuario (sesión antigua o claims de @flit/auth, las dos en `flit:jwt`), el tema,
 * Dr. FLIT y el pie. El dock ya no recibe el módulo activo ni un `onNav`: cada entrada es un enlace y la activa sale de
 * la URL.
 */
export function Shell({
  children,
  onLogout,
  visibleModuleCodes,
  search = "",
}: {
  children: ReactNode;
  onLogout?: () => void;
  /** Módulos RBAC accesibles (`useAccessibleModules`); sin la lista no se filtran los módulos de la SPA. */
  visibleModuleCodes?: string[];
  /** Consulta actual (`?m=…`) para marcar el módulo de la SPA; solo la página `/` la necesita. */
  search?: string;
}) {
  const { dark } = useSuiteTheme();
  const currentUser = useCurrentUser();
  const pathname = usePathname() ?? "";
  // Las entradas del dock con consulta (`…?tab=caja`) se marcan activas y abren su submenú comparando con la URL actual.
  const consultaUrl = useQueryActual()?.toString() ?? "";
  const searchActual = search || consultaUrl;
  const soloCaja = Boolean(currentUser?.isSoloCaja);
  const otTransitOfficeId = useOtTransitOfficeId(
    Boolean(currentUser?.isOtUser),
    pathname,
    soloCaja ? (currentUser?.tenantId ?? SEGMENTO_ORGANISMO_PROPIO) : null,
  );

  const nav = useMemo(
    () =>
      tramitesNav({
        isOtUser: Boolean(currentUser?.isOtUser),
        isOtAdmin: Boolean(currentUser?.isOtAdmin),
        isAdminCompany: Boolean(currentUser?.isAdminCompany),
        isGroupParent: Boolean(currentUser?.isGroupParent),
        tenantId: currentUser?.tenantId ?? null,
        otTransitOfficeId,
        isSoloCaja: soloCaja,
      }),
    [currentUser, otTransitOfficeId, soloCaja],
  );

  const user = useMemo(
    () => ({
      email: currentUser?.email ?? "",
      displayName: currentUser?.displayName ?? null,
      tenantName: currentUser?.tenantName ?? null,
      permissions: currentUser?.permissions ?? [],
      roles: currentUser?.roles ?? [],
      isSuperAdmin: Boolean(currentUser?.isSuperAdmin),
      modules: visibleModuleCodes,
    }),
    [currentUser, visibleModuleCodes],
  );

  const activeModule = pathname.startsWith("/tramites") ? "tramites" : (new URLSearchParams(search).get("m") ?? "dashboard");
  // Mismo criterio que el dock: sin filtro RBAC se ve todo; con filtro, solo si el módulo viene.
  const hasModule = (code: string) => (visibleModuleCodes ? visibleModuleCodes.includes(code) : true);

  // HU #14772 — setting de plataforma (API). Env `NEXT_PUBLIC_DR_FLIT_UI_ENABLED=true` fuerza ON (local/emergencia).
  const [drFlitUiFromApi, setDrFlitUiFromApi] = useState(false);
  useEffect(() => {
    if (!currentUser) return;
    const controller = new AbortController();
    void getDrFlitUiVisibility(controller.signal)
      .then((v) => {
        if (!controller.signal.aborted) setDrFlitUiFromApi(Boolean(v.uiEnabled));
      })
      .catch(() => {
        if (!controller.signal.aborted) setDrFlitUiFromApi(false);
      });
    return () => controller.abort();
  }, [currentUser]);
  const showDrFlitUi = DR_FLIT_UI_ENABLED || drFlitUiFromApi;

  return (
    // HU #13382 — seguimiento global del lote de descarga masiva: el provider envuelve todo para que
    // cualquier página (p. ej. el listado al crear el lote o ante 409 `lote_activo`) pueda pedir que se
    // muestre un lote con `useMostrarLoteDescarga`.
    <LoteDescargaTrackerProvider habilitado={Boolean(currentUser?.puedeDescargaMasiva)}>
      {/* Épica #14676 (HU 5.4) — seguimiento global del lote de carga de documentos (tarjeta hermana de la descarga). */}
      <CargaDocumentosTrackerProvider habilitado={Boolean(currentUser?.puedeCargarDocumentos)} recuperarLicencias={Boolean(currentUser?.isOtUser)}>
        <SuiteShell
          productCode="tramites"
          productName="Trámites"
          nav={nav}
          user={user}
          loadApps={loadApps}
          // Las páginas de Inicio (`/inicio/…`, p. ej. los listados por NIT de Comparendos) marcan el botón Inicio como
          // activo: el shell compara con `homeHref`, y `/inicio` redirige al dashboard.
          homeHref={pathname.startsWith("/inicio/") ? "/inicio" : "/"}
          search={searchActual}
          onLogout={onLogout}
          // HU #14480 — buscador Ctrl K: atajos del listado y placa, solo si el rol ve Trámites en el dock.
          searchActions={ACCIONES_BUSCADOR}
          plateSearch={PLACA_BUSCADOR}
          layout="app"
          overlay={
            <>
              {/* DR. FLIT — HU #14770/#14772: API de plataforma o env de emergencia. */}
              {showDrFlitUi ? (
                <DrFlitAssistant
                  displayName={currentUser?.displayName ?? currentUser?.email ?? null}
                  routeScope={`${pathname}|${activeModule}`}
                  historialPlacaEnabled={hasModule("historial-placa")}
                  canSearchValidaciones={hasModule("validaciones")}
                  // Épica #12718 — al caso de soporte solo va un nombre real: `displayName` es null si el token no lo trae
                  // (no cae al correo); sin nombre, la persona lo escribe.
                  supportContact={{ name: currentUser?.displayName ?? null, email: currentUser?.email || null }}
                />
              ) : null}
              {/* HU #13382 — aviso del lote arriba a la derecha del contenido: fuera de la barra de marca (#12237),
                  del dock y del botón de Dr. FLIT. */}
              <LoteDescargaTracker />
              <CargaDocumentosTracker />
            </>
          }
          footer={
            <footer
              className="shrink-0 px-4 md:px-6 py-2 border-t text-[10px] text-center"
              style={{
                borderColor: dark ? "rgba(255,255,255,0.08)" : "var(--color-flit-gray)",
                color: dark ? "rgba(255,255,255,0.55)" : "rgba(22,39,68,0.6)",
              }}
            >
              <a href={FLIT_PRIVACY_POLICY_URL} target="_blank" rel="noopener noreferrer" className="underline-offset-2 hover:underline">
                Políticas de Privacidad y Términos de Uso
              </a>{" "}
              · © 2026 FLIT · Todos los derechos reservados · Protegido por cifrado TLS · Auditoría continua · ISO 27001
            </footer>
          }
        >
          {children}
        </SuiteShell>
      </CargaDocumentosTrackerProvider>
    </LoteDescargaTrackerProvider>
  );
}
