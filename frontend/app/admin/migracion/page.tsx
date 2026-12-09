"use client";

import { useState } from "react";
import { PESTANAS_LISTA_CLS, pestanaClass } from "@flit/ui/Pestanas";
import { Icono } from "@flit/ui/Icono";
import { useRouter } from "next/navigation";
import { ModuleTitle } from "@/components/atom/modules/ModuleTitle";
import { CargueMasivo } from "@/components/admin/migracion/CargueMasivo";
import { ComoSeUsa } from "@/components/admin/migracion/ComoSeUsa";
import { MigrarUno } from "@/components/admin/migracion/MigrarUno";

/**
 * Consola de migración V1 → V2.
 *
 * **Esta ruta es intencionalmente invisible**: no aparece en el menú del dashboard ni enlazada
 * desde ninguna parte, y se entra escribiendo la URL. No es seguridad —el gate real es el
 * middleware, que reserva todo `/admin/*` a SuperAdmin— sino alcance: es una herramienta temporal
 * de una migración concreta, y un elemento de menú sugeriría que es parte del producto. Cuando V1
 * se apague, esto se borra sin haber tocado la navegación.
 *
 * El botón que de verdad protege no está aquí sino en el ambiente: `MigracionApi:Enabled` viene
 * apagado por defecto, así que en un ambiente que no esté en plena ola la consola carga y dice que
 * el migrador no está disponible.
 */
export default function AdminMigracionPage() {
  const router = useRouter();
  const [pestana, setPestana] = useState<"uno" | "masivo">("uno");

  return (
    <div className="flex min-h-screen flex-col gap-4 px-4 pb-10 pt-6 md:px-6">
      <button
        type="button"
        onClick={() => router.push("/")}
        className="flex w-fit min-h-[1.5rem] items-center gap-1.5 text-xs font-semibold"
        style={{ color: "var(--color-flit-brand)" }}
      >
        <Icono nombre="izquierda" className="h-3.5 w-3.5" />
        Volver al inicio
      </button>

      <ModuleTitle
        title="Migración V1 → V2"
        subtitle="Trae trámites del sistema anterior. Reintentar es seguro: un trámite que ya está migrado no se duplica."
      />

      <ComoSeUsa />

      <div className="flex flex-1 flex-col rounded-2xl border border-border bg-card/60 p-4">
        <div
          role="tablist"
          aria-label="Modo de migración"
          className={PESTANAS_LISTA_CLS}
        >
          <Pestana
            activa={pestana === "uno"}
            onClick={() => setPestana("uno")}
            etiqueta="Un trámite"
          />
          <Pestana
            activa={pestana === "masivo"}
            onClick={() => setPestana("masivo")}
            etiqueta="Carga masiva"
          />
        </div>

        <div className="mt-4">{pestana === "uno" ? <MigrarUno /> : <CargueMasivo />}</div>
      </div>
    </div>
  );
}

function Pestana({
  activa,
  onClick,
  etiqueta,
}: {
  activa: boolean;
  onClick: () => void;
  etiqueta: string;
}) {
  return (
    <button
      type="button"
      role="tab"
      aria-selected={activa}
      onClick={onClick}
      className={pestanaClass(activa)}
    >
      {etiqueta}
    </button>
  );
}
