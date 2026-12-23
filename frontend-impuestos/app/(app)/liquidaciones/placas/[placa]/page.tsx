"use client";

import { useParams } from "next/navigation";
import { useSesion } from "@/components/ImpuestosShell";
import { DetallePlaca } from "@/components/liquidaciones/DetallePlaca";
import { normalizarPlaca } from "@/lib/liquidaciones/formato";
import { PERMISOS, tienePermiso } from "@/lib/sesion";

/** /liquidaciones/placas/[placa] (B6, D9): detalle de la placa con sus ejecuciones en acordeones. */
export default function PaginaDetallePlaca() {
  const { placa } = useParams<{ placa: string }>();
  const { sesion } = useSesion();
  return (
    <DetallePlaca
      placa={normalizarPlaca(decodeURIComponent(placa))}
      puedeLiquidar={tienePermiso(sesion, PERMISOS.liquidacionesCrear)}
      puedeVerPropietario={tienePermiso(sesion, PERMISOS.liquidacionesVer)}
      puedeDescargar={tienePermiso(sesion, PERMISOS.recibosDescargar)}
      esSuperAdmin={sesion?.esSuperAdmin === true}
    />
  );
}
