"use client";

import Link from "next/link";
import { InlineAlert } from "@flit/ui";
import { AVISO_CON_BOTON_CLS, controlCls } from "@/components/ui/estilos";
import { textosDp } from "@/lib/textosDp";
import { useCarga } from "@/lib/useCarga";

/** Para quien aprueba el texto legal de la empresa (DP 2.0, S4.6). Si no se pudo leer no estorba: la pantalla del texto lo dice. */
export function AvisoTextos() {
  const { datos } = useCarga("inicio-textos-dp", (signal) => textosDp.estado("empresa", signal));
  if (!datos || (datos.vigente && !datos.flitMejoro)) return null;
  const accion = (
    <Link href="/configuracion/textos-dp" className={controlCls(false)}>
      {datos.vigente ? "Comparar los textos" : "Ver el texto"}
    </Link>
  );
  return datos.vigente ? (
    <InlineAlert tone="info" title="FLIT mejoró su texto de los derechos de petición" action={accion} className={AVISO_CON_BOTON_CLS}>
      El de tu empresa sigue saliendo igual. Compáralos y decide qué tomar.
    </InlineAlert>
  ) : (
    <InlineAlert tone="warning" title="Hoy no puede salir ninguna carta" action={accion} className={AVISO_CON_BOTON_CLS}>
      No hay un texto aprobado para los derechos de petición de tu empresa.
    </InlineAlert>
  );
}
