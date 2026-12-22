"use client";

import { Icono } from "@flit/ui/Icono";
import { useRouter } from "next/navigation";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { ConfiguracionMensajesView } from "@/components/admin/plataforma/ConfiguracionMensajesView";
import { ToastProvider } from "@/components/admin/Toast";

/**
 * Épica #14775 (HU 1.3) — SuperAdmin de FLIT → Plataforma → Configuración de mensajes.
 * Ruta protegida por `superAdminOnly: true` en `frontend/lib/nav/module-access.ts`.
 */
export default function AdminConfiguracionMensajesPage() {
  const router = useRouter();

  return (
    <ToastProvider>
      <div className="flex flex-col gap-4 px-4 pt-6 pb-10 md:px-6">
        <button
          type="button"
          onClick={() => router.push("/")}
          className="flex w-fit items-center gap-1.5 rounded-md text-xs font-semibold text-flit-brand-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
        >
          <Icono nombre="izquierda" className="h-3.5 w-3.5" />
          Volver al inicio
        </button>

        <ModuleTitle
          title="Configuración de mensajes"
          subtitle="Correos de notificación del Super Administrador, correos por Organismo de Tránsito y límite global de caracteres del muro de mensajes por trámite. Solo SuperAdmin."
        />

        <ConfiguracionMensajesView />
      </div>
    </ToastProvider>
  );
}
