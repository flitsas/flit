"use client";

import { Icono } from "@flit/ui/Icono";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { useRouter } from "next/navigation";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { ToastProvider } from "@/components/admin/Toast";
import { ADMIN_BACK_LINK_CLS } from "@/components/admin/admin-ui-styles";
import { ClasesTarifarioConsole } from "@/components/admin/plataforma/clases-tarifario/ClasesTarifarioConsole";
import { usePermissions } from "@/hooks/usePermissions";

/**
 * SuperAdmin — Plataforma → Clases de tarifario (HU #15291, Feature #15280, Épica #15203).
 * Catálogo canónico y mapeos RUNT / organismo. El catch-all `/admin` ya es SuperAdmin; se repite
 * la comprobación como defensa en profundidad. Sin permiso RBAC nuevo.
 */
export default function AdminClasesTarifarioPage() {
  const { isSuperAdmin } = usePermissions();

  if (!isSuperAdmin) return <NoAccess />;

  return (
    <ToastProvider>
      <ClasesTarifarioPage />
    </ToastProvider>
  );
}

function NoAccess() {
  return (
    <div className="flex min-h-[50dvh] flex-col items-center justify-center gap-3 px-4 text-center">
      <IconoAviso tipo="error" className="h-8 w-8" />
      <p className="text-sm font-medium" style={{ color: "var(--color-flit-primary)" }}>
        No tienes permiso para administrar las clases de tarifario.
      </p>
    </div>
  );
}

function ClasesTarifarioPage() {
  const router = useRouter();
  return (
    <div className="flex flex-col gap-4 px-4 pt-6 pb-10 md:px-6">
      <button type="button" onClick={() => router.push("/")} className={ADMIN_BACK_LINK_CLS}>
        <Icono nombre="izquierda" className="h-3.5 w-3.5" /> Volver al inicio
      </button>

      <ModuleTitle
        title="Clases de tarifario"
        subtitle="Cadena canónica de compañía; solo SuperAdmin."
        ilustracion="configuracion"
      />

      <ClasesTarifarioConsole />
    </div>
  );
}
