"use client";

import { useEffect, useRef } from "react";
import Link from "next/link";
import { ShieldOff } from "lucide-react";
import { buttonClass } from "@flit/ui/Button";
import { OT_SIN_ALCANCE_TEXTO } from "./ot-fuera-de-alcance";

/**
 * HU #14968 — pantalla «Sin alcance»: el trámite existe pero su cliente no está en la asignación del
 * usuario OT. No recibe ni pinta ningún dato del trámite (Habeas Data: no revelar placa, cliente ni
 * estado). El foco cae en el título y el bloque se anuncia como alerta.
 */
export function OtSinAlcance({
  volverHref,
  onVolver,
  titleId,
}: {
  /** id del título, para que un diálogo contenedor lo use en `aria-labelledby`. */
  titleId?: string;
  /** Destino de «Volver a la bandeja» cuando es navegación. */
  volverHref?: string;
  /** Alternativa cuando la pantalla vive dentro de un modal: cierra y deja la bandeja visible. */
  onVolver?: () => void;
}) {
  const tituloRef = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    tituloRef.current?.focus();
  }, []);

  const botonCls = `${buttonClass({ variant: "primary", size: "md" })} w-full sm:w-auto`;

  return (
    <div
      role="alert"
      data-testid="ot-sin-alcance"
      className="mx-auto flex w-full max-w-md flex-col items-center gap-3 px-4 py-14 text-center"
    >
      <div
        className="flex h-12 w-12 items-center justify-center rounded-xl bg-flit-brand/10"
        style={{ color: "var(--color-flit-brand)" }}
        aria-hidden="true"
      >
        <ShieldOff className="h-6 w-6" />
      </div>
      <h2
        ref={tituloRef}
        id={titleId}
        tabIndex={-1}
        className="text-base font-semibold text-flit-primary outline-none"
      >
        Sin alcance
      </h2>
      <p className="text-sm text-muted-foreground">{OT_SIN_ALCANCE_TEXTO}</p>
      {volverHref ? (
        <Link href={volverHref} className={botonCls}>
          Volver a la bandeja
        </Link>
      ) : (
        <button type="button" onClick={onVolver} className={botonCls}>
          Volver a la bandeja
        </button>
      )}
    </div>
  );
}
