"use client";

import { useRouter } from "next/navigation";
import { Suspense, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { ADMIN_BACK_LINK_CLS } from "@/components/admin/admin-ui-styles";
import { SIN_EDICION } from "@/components/admin/montos-anuales/EditorMontos";
import { useAvisoSalida } from "@/components/admin/montos-anuales/useAvisoSalida";
import { TarifasSoatConsole } from "@/components/admin/plataforma/tarifas-soat/TarifasSoatConsole";
import { SIN_PERMISO_SOAT } from "@/components/admin/plataforma/tarifas-soat/tramos-ui";
import { ToastProvider } from "@/components/admin/Toast";
import { UiStateBoundary } from "@/components/admin/UiStateBoundary";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { usePermissions } from "@/hooks/usePermissions";

/**
 * SuperAdmin — Plataforma → Tarifas SOAT (HU #15300, Feature #15282, Épica #15203). El catch-all `/admin` ya es
 * SuperAdmin; se repite la comprobación como defensa en profundidad. Sin permiso RBAC nuevo.
 */
export default function AdminTarifasSoatPage() {
  const { isSuperAdmin } = usePermissions();

  if (!isSuperAdmin) return <NoAccess />;

  return (
    <ToastProvider>
      {/* La consola lee el año de la URL. */}
      <Suspense fallback={<UiStateBoundary status="loading">{null}</UiStateBoundary>}>
        <TarifasSoatPage />
      </Suspense>
    </ToastProvider>
  );
}

function NoAccess() {
  return (
    <div className="flex min-h-[50dvh] flex-col items-center justify-center gap-3 px-4 text-center">
      <IconoAviso tipo="error" className="h-8 w-8" />
      <p className="text-sm font-medium" style={{ color: "var(--color-flit-primary)" }}>
        {SIN_PERMISO_SOAT}
      </p>
    </div>
  );
}

function TarifasSoatPage() {
  const router = useRouter();
  const [edicion, setEdicion] = useState(SIN_EDICION);
  const { pedirSalida, modal } = useAvisoSalida({ pendientes: edicion.cambios.length, guardando: edicion.guardando });

  return (
    <div className="flex flex-col gap-4 px-4 pt-6 pb-10 md:px-6">
      <button type="button" onClick={() => pedirSalida(() => router.push("/"))} className={ADMIN_BACK_LINK_CLS}>
        <Icono nombre="izquierda" className="h-3.5 w-3.5" /> Volver al inicio
      </button>

      <ModuleTitle
        title="Tarifas SOAT"
        subtitle="Prima de renovación por clase, cilindraje y año."
        ilustracion="configuracion"
      />

      <TarifasSoatConsole edicion={edicion} onEdicion={setEdicion} />
      {modal}
    </div>
  );
}
