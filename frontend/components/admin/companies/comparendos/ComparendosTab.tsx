"use client";

// HU #14768 (Feature #14766, Épica #12553) — pestaña «Comparendos» de la ficha de la compañía (solo SuperAdmin y con el
// producto Comparendos encendido): NITs monitoreados y frecuencia de consulta, para dejar listas las tarjetas del
// dashboard de la compañía sin salir de Trámites. Cada sección carga y falla por su cuenta, sin romper el resto de la ficha.
import { ComparendosFrecuenciaSection } from "./ComparendosFrecuenciaSection";
import { ComparendosNitsSection } from "./ComparendosNitsSection";

export function ComparendosTab({ tenantId }: { tenantId: string }) {
  return (
    <div className="flex flex-col gap-8">
      <p className="text-sm text-muted-foreground">
        Dos pasos: indica qué NITs se consultan y cada cuánto. Las tarjetas del dashboard de la compañía se llenan con
        el resultado.
      </p>
      <ComparendosNitsSection tenantId={tenantId} />
      <hr className="border-border" />
      <ComparendosFrecuenciaSection tenantId={tenantId} />
    </div>
  );
}
