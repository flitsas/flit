"use client";

import { useState } from "react";
import { useSesion } from "@/components/ComparendosShell";
import { MembreteEmpresa } from "@/components/membrete/MembreteEmpresa";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { P } from "@/lib/nav";

/** DP 2.0 (S3.4): las imágenes, el color y el texto con que salen los documentos y correos de la empresa. */
export default function MembreteDeLaEmpresa() {
  const { sesion } = useSesion();
  const [empresa, setEmpresa] = useState<string | null>(null);
  return (
    <Requiere permiso={P.configuracionVer}>
      <section className="flex flex-col gap-6">
        <Encabezado titulo="Membrete" ilustracion="firmas" descripcion="Las imágenes, el color y el texto con que salen los documentos y correos de Comparendos de tu empresa." />
        {sesion?.usuario.esSuperAdmin && <SelectorEmpresa valor={empresa} onCambio={setEmpresa} />}
        <MembreteEmpresa key={empresa ?? "propia"} empresa={empresa} />
      </section>
    </Requiere>
  );
}
