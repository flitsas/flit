"use client";

import { InlineAlert } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";

/** DP 2.0: página reservada en la base del sprint. La hace la pieza S4.3. */
export default function CanalesDeOrganismos() {
  return (
    <Requiere superAdmin>
      <section className="flex flex-col gap-4">
        <Encabezado titulo="Canal de cada organismo" descripcion="Por dónde recibe peticiones cada organismo de tránsito y a qué correos se le escribe." />
        <InlineAlert tone="info">Esta pantalla todavía no está disponible.</InlineAlert>
      </section>
    </Requiere>
  );
}
