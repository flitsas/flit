"use client";

import { useCallback, useState } from "react";
import { SelectorEmpresa } from "@/components/SelectorEmpresa";
import { BOTON_PRIMARIO_CLS, ETIQUETA_CLS, FECHA_CLS } from "@/components/ui/estilos";
import { diaColombia } from "@/lib/format/date";
import type { EmpresaResumen } from "@/lib/tipos";

export interface FiltrosDeSeguimiento {
  empresa: string | null;
  /** «aaaa-mm-ddThh:mm» de Colombia; null = desde las 8:00 a. m. del día hábil anterior. */
  desde: string | null;
  /** «aaaa-mm-dd»; null = hasta ahora. */
  hasta: string | null;
}

/**
 * Empresa y periodo. Basta con elegir la empresa: las fechas ya vienen puestas y solo viajan si alguien las cambia, así el enlace
 * guardado sirve todos los días.
 */
export function FiltrosSeguimiento({ valor, desdeVigente, onAplicar }: { valor: FiltrosDeSeguimiento; desdeVigente: string; onAplicar: (f: FiltrosDeSeguimiento) => void }) {
  const hoy = diaColombia();
  const [empresa, setEmpresa] = useState(valor.empresa);
  const [desde, setDesde] = useState<string | null>(null);
  // null = sin tocar. «Hoy» no se guarda: con la pestaña abierta de un día para otro, seguiría pidiendo el día anterior.
  const [hasta, setHasta] = useState<string | null>(null);
  const verDesde = desde ?? desdeVigente;
  const verHasta = hasta ?? valor.hasta ?? hoy;
  // Con una sola empresa no hay nada que elegir.
  const alCargar = useCallback(
    (empresas: EmpresaResumen[]) => {
      if (!valor.empresa && empresas.length === 1) onAplicar({ ...valor, empresa: empresas[0]!.id });
    },
    [valor, onAplicar],
  );
  const aplicar = () => {
    const hastaElegido = verHasta && verHasta !== hoy ? verHasta : null;
    // Sin tocar el «Desde», solo viaja si ya venía en la dirección: el que se ve lo calculó el servidor. Vacío, lo vuelve a calcular.
    setDesde(null);
    setHasta(null);
    onAplicar({ empresa, desde: desde === null ? valor.desde : desde || null, hasta: hastaElegido });
  };

  return (
    <div className="flex flex-wrap items-end gap-3 max-sm:[&>label]:w-full">
      <SelectorEmpresa etiquetaArriba valor={empresa} onCambio={setEmpresa} onCargadas={alCargar} />
      <label className={ETIQUETA_CLS}>
        Desde
        <input type="datetime-local" className={`${FECHA_CLS} w-full sm:w-56`} value={verDesde} max={`${hoy}T23:59`} onChange={(e) => setDesde(e.target.value)} />
      </label>
      <label className={ETIQUETA_CLS}>
        Hasta
        <input type="date" className={`${FECHA_CLS} w-full sm:w-40`} value={verHasta} max={hoy} onChange={(e) => setHasta(e.target.value)} />
      </label>
      <button type="button" className={BOTON_PRIMARIO_CLS} disabled={!empresa} onClick={aplicar}>
        Consultar
      </button>
    </div>
  );
}
