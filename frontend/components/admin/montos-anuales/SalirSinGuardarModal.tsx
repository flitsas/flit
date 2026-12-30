"use client";

import { Button } from "@flit/ui/Button";
import { Modal } from "@/components/atom/Modal";
import { plural } from "./textos";

export type MotivoSalida = { tipo: "anio"; anio: number } | { tipo: "salir" } | { tipo: "descartar" } | { tipo: "guardando" };

function textosDe(motivo: MotivoSalida, n: number) {
  const sePierden = `${plural(n, "se pierde", "se pierden")} ${n} ${plural(n, "cambio", "cambios")}`;
  switch (motivo.tipo) {
    case "anio":
      return {
        titulo: "Tienes cambios sin guardar",
        cuerpo: `Si cambias de año ${sePierden} de ${motivo.anio}.`,
        seguir: "Seguir editando",
        descartar: "Descartar y cambiar",
      };
    case "salir":
      return {
        titulo: "Tienes cambios sin guardar",
        cuerpo: `Si sales ${sePierden}.`,
        seguir: "Seguir editando",
        descartar: "Descartar y salir",
      };
    case "descartar":
      return {
        titulo: "Descartar cambios",
        cuerpo: `${sePierden[0].toUpperCase()}${sePierden.slice(1)} sin guardar.`,
        seguir: "Seguir editando",
        descartar: "Descartar cambios",
      };
    case "guardando":
      return {
        titulo: "Aún se están guardando los cambios",
        cuerpo: "Si sales ahora no verás si se guardaron.",
        seguir: "Quedarme",
        descartar: "Salir",
      };
  }
}

/** Aviso único antes de perder cambios (spec #15299 §3.6). Escape, la X y el fondo equivalen a seguir. */
export function SalirSinGuardarModal({
  motivo,
  cambios,
  onSeguir,
  onDescartar,
}: {
  motivo: MotivoSalida;
  cambios: number;
  onSeguir: () => void;
  onDescartar: () => void;
}) {
  const { titulo, cuerpo, seguir, descartar } = textosDe(motivo, cambios);
  return (
    <Modal
      open
      onClose={onSeguir}
      size="sm"
      title={titulo}
      footer={
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" data-autofocus onClick={onSeguir}>
            {seguir}
          </Button>
          <Button variant="alerta" onClick={onDescartar}>
            {descartar}
          </Button>
        </div>
      }
    >
      <p className="text-sm">{cuerpo}</p>
    </Modal>
  );
}
