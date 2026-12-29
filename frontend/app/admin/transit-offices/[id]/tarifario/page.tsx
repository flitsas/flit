"use client";

import { useParams } from "next/navigation";
import { Suspense } from "react";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { ToastProvider } from "@/components/admin/Toast";
import { OtHubLayout } from "@/components/admin/transit-offices/OtHubLayout";
import { OtTarifarioSection } from "@/components/admin/transit-offices/tarifario/OtTarifarioSection";
import { usePermissions } from "@/hooks/usePermissions";
import { TEXTO_SIN_ACCESO_TARIFARIO } from "@/lib/api/admin-ot-tarifario";

/**
 * Tarifario de compañía del organismo (HU #15295, Feature #15281, Épica #15203). Exclusivo de SuperAdmin: el borde ya lo
 * exige (`admin-transit-offices-config`) y aquí se repite antes de montar nada que llame a la API.
 */
export default function OtTarifarioPage() {
  const { isSuperAdmin } = usePermissions();
  const { id } = useParams<{ id: string }>();

  if (!isSuperAdmin) return <NoAccess />;

  return (
    <ToastProvider>
      <OtHubLayout transitOfficeId={id} activeTab="tarifario" moduleTitle="Administración OT — Tarifario" surface="plano">
        <Suspense fallback={null}>
          <OtTarifarioSection key={id} transitOfficeId={id} />
        </Suspense>
      </OtHubLayout>
    </ToastProvider>
  );
}

function NoAccess() {
  return (
    <div className="flex min-h-[50dvh] flex-col items-center justify-center gap-3 px-4 text-center">
      <IconoAviso tipo="error" className="h-8 w-8" />
      <p className="text-sm font-medium text-flit-primary">{TEXTO_SIN_ACCESO_TARIFARIO}</p>
    </div>
  );
}
