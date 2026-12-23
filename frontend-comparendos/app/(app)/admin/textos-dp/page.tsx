"use client";

import { InlineAlert } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";

/** DP 2.0: página reservada en la base del sprint. La hace la pieza S4.6. */
export default function TextoDeFlit() {
  return (
    <Requiere superAdmin>
      <section className="flex flex-col gap-4">
        <Encabezado titulo="Texto de FLIT para los derechos de petición" descripcion="El que usa toda empresa sin una versión propia aprobada." />
        <InlineAlert tone="info">Esta pantalla todavía no está disponible.</InlineAlert>
      </section>
    </Requiere>
  );
}
