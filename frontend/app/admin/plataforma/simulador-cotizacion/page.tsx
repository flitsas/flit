"use client";

import { useRouter } from "next/navigation";
import { useCallback, useEffect, useRef, useState } from "react";
import { Icono } from "@flit/ui/Icono";
import { IconoAviso } from "@flit/ui/IconoAviso";
import { ADMIN_BACK_LINK_CLS } from "@/components/admin/admin-ui-styles";
import { SIN_PERMISO_SIMULADOR } from "@/components/admin/plataforma/simulador-cotizacion/simulador-textos";
import { SimuladorCotizacionConsole } from "@/components/admin/plataforma/simulador-cotizacion/SimuladorCotizacionConsole";
import { ToastProvider } from "@/components/admin/Toast";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { usePermissions } from "@/hooks/usePermissions";

/**
 * SuperAdmin — Plataforma → Simulador de cotización (HU #15311, Feature #15286, Épica #15203). El catch-all `/admin` ya
 * es SuperAdmin; se repite la comprobación como defensa en profundidad. Sin permiso RBAC nuevo.
 */
export default function AdminSimuladorCotizacionPage() {
  const { isSuperAdmin } = usePermissions();
  const [negado, setNegado] = useState(false);
  const alNegar = useCallback(() => setNegado(true), []);

  if (!isSuperAdmin || negado) return <NoAccess enfocar={negado} />;

  return (
    <ToastProvider>
      <SimuladorCotizacionPage onSinAcceso={alNegar} />
    </ToastProvider>
  );
}

/** `enfocar`: reemplaza a la consola tras un 403, así que el control con el foco desapareció. */
function NoAccess({ enfocar }: { enfocar: boolean }) {
  const titulo = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    if (enfocar) titulo.current?.focus();
  }, [enfocar]);
  return (
    <div className="flex min-h-[50dvh] flex-col items-center justify-center gap-3 px-4 text-center">
      <IconoAviso tipo="error" className="h-8 w-8" />
      <h1
        ref={titulo}
        tabIndex={-1}
        className="text-sm font-medium focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--di-action)]"
        style={{ color: "var(--color-flit-primary)" }}
      >
        {SIN_PERMISO_SIMULADOR}
      </h1>
    </div>
  );
}

function SimuladorCotizacionPage({ onSinAcceso }: { onSinAcceso: () => void }) {
  const router = useRouter();
  return (
    <div className="flex flex-col gap-4 px-4 pt-6 pb-10 md:px-6">
      <button type="button" onClick={() => router.push("/")} className={ADMIN_BACK_LINK_CLS}>
        <Icono nombre="izquierda" className="h-3.5 w-3.5" /> Volver al inicio
      </button>

      <ModuleTitle
        title="Simulador de cotización"
        subtitle="Calcula el costo de un trámite sin crearlo."
        ilustracion="configuracion"
      />

      <SimuladorCotizacionConsole onSinAcceso={onSinAcceso} />
    </div>
  );
}
