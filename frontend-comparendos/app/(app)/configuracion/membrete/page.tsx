"use client";

import { InlineAlert } from "@flit/ui";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { P } from "@/lib/nav";

/** DP 2.0: página reservada en la base del sprint. La hace la pieza S3.4. */
export default function MembreteDeLaEmpresa() {
  return (
    <Requiere permiso={P.configuracionVer}>
      <section className="flex flex-col gap-4">
        <Encabezado titulo="Membrete" descripcion="Las imágenes con que salen los documentos y correos de Comparendos de tu empresa." />
        <InlineAlert tone="info">Esta pantalla todavía no está disponible.</InlineAlert>
      </section>
    </Requiere>
  );
}
