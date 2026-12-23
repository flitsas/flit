"use client";

import { InlineAlert } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { P } from "@/lib/nav";

/** DP 2.0: página reservada en la base del sprint. La hace la pieza S4.6. */
export default function TextoDeLosDp() {
  return (
    <Requiere permiso={P.dpGenerar}>
      <section className="flex flex-col gap-4">
        <Encabezado titulo="Texto de los derechos de petición" descripcion="El texto con que salen las cartas de tu empresa." />
        <InlineAlert tone="info">Esta pantalla todavía no está disponible.</InlineAlert>
      </section>
    </Requiere>
  );
}
