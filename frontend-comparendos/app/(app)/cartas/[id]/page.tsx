"use client";

import { Suspense, useState } from "react";
import Link from "next/link";
import { useParams, useSearchParams } from "next/navigation";
import { Miga } from "@flit/ui";
import { FichaCarta } from "@/components/cartas/FichaCarta";
import { nombreOrigen, volverSeguro } from "@/components/detalle/ruta";
import { useEscapeVuelve } from "@/components/detalle/useEscapeVuelve";
import { Requiere } from "@/components/Pantalla";
import { P } from "@/lib/nav";

function Contenido() {
  const { id } = useParams<{ id: string }>();
  const volver = volverSeguro(useSearchParams().get("volver"), "/cartas");
  const [radicado, setRadicado] = useState<string | null>(null);
  useEscapeVuelve(volver);
  return (
    <section className="flex flex-col gap-3">
      <Miga
        items={[{ etiqueta: nombreOrigen(volver), href: volver }, { etiqueta: radicado ?? "Carta" }]}
        enlace={({ href, className, children }) => (
          <Link href={href} className={className}>
            {children}
          </Link>
        )}
      />
      <FichaCarta key={id} id={id} onCargada={setRadicado} />
    </section>
  );
}

/** DP 2.0 (S4.2): la ficha de una carta, como página propia. «Volver» y Escape regresan a la pantalla de origen. */
export default function Carta() {
  return (
    <Requiere permiso={P.bandejaVer}>
      <Suspense fallback={null}>
        <Contenido />
      </Suspense>
    </Requiere>
  );
}
