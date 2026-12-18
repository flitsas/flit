"use client";

import { ArrowLeft } from "lucide-react";
import { useRouter } from "next/navigation";
import { ToastProvider } from "@/components/admin/Toast";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { SesionPoliticaPanel } from "@/components/admin/plataforma/SesionPoliticaPanel";

/**
 * SuperAdmin — Plataforma → Sesión (HU #14835, épica #14492, ADR-0097 C).
 * Minutos sin actividad para cerrar la sesión y minutos para avisar antes del cierre. Solo SuperAdmin.
 */
export default function AdminSesionPage() {
  const router = useRouter();

  return (
    <ToastProvider>
    <div className="flex min-h-screen flex-col gap-4 px-4 pt-6 pb-10 md:px-6">
      <button
        type="button"
        onClick={() => router.push("/")}
        className="flex w-fit items-center gap-1.5 rounded-md text-xs font-semibold text-flit-brand-ink focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-flit-brand"
      >
        <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" />
        Volver al inicio
      </button>

      <ModuleTitle
        title="Sesión"
        subtitle="Minutos de inactividad para cerrar la sesión y minutos para avisar antes del cierre. Aplica a todos los usuarios de FLIT. Solo SuperAdmin."
      />

      <div className="flex flex-1 flex-col rounded-2xl border border-border bg-card/60 p-4">
        <SesionPoliticaPanel />
      </div>
    </div>
    </ToastProvider>
  );
}
