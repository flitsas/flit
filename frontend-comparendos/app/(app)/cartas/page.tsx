"use client";

import { InlineAlert } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { P } from "@/lib/nav";

/** DP 2.0: página reservada en la base del sprint. La hace la pieza S4.2. */
export default function Cartas() {
  return (
    <Requiere permiso={P.bandejaVer}>
      <section className="flex flex-col gap-4">
        <Encabezado titulo="Cartas a organismos" descripcion="Los derechos de petición enviados a cada organismo de tránsito, con sus comparendos y respuestas." />
        <InlineAlert tone="info">Esta pantalla todavía no está disponible.</InlineAlert>
      </section>
    </Requiere>
  );
}
