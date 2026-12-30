"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import type { UiStatus } from "@/components/admin/UiStateBoundary";
import { listVehicleTariffClasses, type VehicleTariffClass } from "@/lib/api/admin-plataforma-clases-tarifario";
import { esAborto } from "./clases-tarifario-ui";

export interface CatalogoClases {
  clases: VehicleTariffClass[];
  status: UiStatus;
  /** La última carga terminada falló. Se mantiene durante el reintento, para que el aviso no parpadee. */
  fallo: boolean;
  recargar: () => void;
}

/** Catálogo único de clases canónicas: lo comparten las tres pestañas, que quedan montadas a la vez (CR-5). */
export function useClasesCanonicas(): CatalogoClases {
  const [clases, setClases] = useState<VehicleTariffClass[]>([]);
  const [status, setStatus] = useState<UiStatus>("loading");
  const [fallo, setFallo] = useState(false);
  const carga = useRef<AbortController | null>(null);

  const recargar = useCallback(() => {
    carga.current?.abort();
    const controller = new AbortController();
    carga.current = controller;
    setStatus("loading");
    listVehicleTariffClasses(controller.signal).then(
      (list) => {
        if (controller.signal.aborted) return;
        setClases(list);
        setFallo(false);
        setStatus(list.length === 0 ? "empty" : "ready");
      },
      (err) => {
        if (controller.signal.aborted || esAborto(err)) return;
        setFallo(true);
        setStatus("error");
      },
    );
  }, []);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- carga inicial
    recargar();
    return () => carga.current?.abort();
  }, [recargar]);

  return { clases, status, fallo, recargar };
}
