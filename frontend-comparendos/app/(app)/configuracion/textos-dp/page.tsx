"use client";

import { useState } from "react";
import { EstadoVacio } from "@flit/ui";
import { useSesion } from "@/components/ComparendosShell";
import { Encabezado, Requiere } from "@/components/Pantalla";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { TextosDp } from "@/components/textos/TextosDp";
import { P } from "@/lib/nav";

/** DP 2.0 (S4.6): el texto legal de la empresa, que edita y aprueba su abogado. */
export default function TextoDeLosDp() {
  const { sesion } = useSesion();
  const esSuper = !!sesion?.usuario.esSuperAdmin;
  const [empresa, setEmpresa] = useState<string | null>(null);
  return (
    <Requiere permiso={P.dpGenerar}>
      <section className="flex flex-col gap-6">
        <Encabezado ilustracion="documentos" titulo="Texto de los derechos de petición" descripcion="El texto con que salen las cartas y las insistencias de tu empresa." />
        {esSuper && <SelectorEmpresa valor={empresa} onCambio={setEmpresa} />}
        {esSuper && !empresa ? (
          <EstadoVacio titulo="Elige una empresa" mensaje="Selecciona una empresa para ver con qué texto salen sus cartas. El de FLIT se edita en Administración." />
        ) : (
          <TextosDp key={empresa ?? "propia"} alcance="empresa" empresa={empresa} />
        )}
      </section>
    </Requiere>
  );
}
