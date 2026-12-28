"use client";

import { Encabezado, Requiere } from "@/components/Pantalla";
import { TextosDp } from "@/components/textos/TextosDp";

/** DP 2.0 (S4.6): el texto legal de FLIT. */
export default function TextoDeFlit() {
  return (
    <Requiere superAdmin>
      <section className="flex flex-col gap-6">
        <Encabezado ilustracion="documentos" titulo="Texto de FLIT para los derechos de petición" descripcion="El que usa toda empresa sin un texto propio aprobado." />
        <TextosDp alcance="flit" />
      </section>
    </Requiere>
  );
}
