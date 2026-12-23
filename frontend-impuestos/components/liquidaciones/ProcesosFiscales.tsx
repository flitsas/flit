"use client";

import { useId, useState } from "react";
import { ENLACE_ACCION_CLS, TEXTO_SECUNDARIO_CLS } from "@/components/comun/estilos";
import { PROCESOS_FISCALES_VISIBLES, TEXTOS_VIGENCIA, detalleProcesoFiscal, verMasProcesos } from "@/lib/flota/textos";
import type { Periodo } from "@/lib/liquidaciones/tipos";

type VigenciaConProcesos = Pick<Periodo, "noLiquidable" | "motivoNoLiquidable" | "procesosFiscales">;

const procesos = (v: VigenciaConProcesos) => v.procesosFiscales ?? [];

/** 1.6.0: la columna «Proceso fiscal» aparece si alguna vigencia trae procesos fiscales o el motivo del portal. */
export function hayProcesoFiscal(vigencias: VigenciaConProcesos[]): boolean {
  return vigencias.some((v) => procesos(v).length > 0 || Boolean(v.motivoNoLiquidable?.trim()));
}

/** Texto del total sin valor: «Por confirmar» si la vigencia no se liquida o tiene procesos fiscales; si no, «Sin dato» (undefined). */
export function vacioTotal(v: VigenciaConProcesos): string | undefined {
  return v.noLiquidable || procesos(v).length > 0 ? TEXTOS_VIGENCIA.porConfirmar : undefined;
}

/**
 * Celda «Proceso fiscal» de una vigencia: lista compacta (descripción y, en tinta secundaria, estado, resolución y código);
 * sin procesos, el motivo del portal; sin nada, «Ninguno». Más de 3 procesos: los 3 primeros y «Ver N más» (aria-expanded).
 * Todo texto del portal se pinta como texto, nunca como HTML.
 */
export function ProcesosFiscales({ vigencia }: { vigencia: VigenciaConProcesos }) {
  const [abierto, setAbierto] = useState(false);
  const id = useId();
  const lista = procesos(vigencia);
  if (lista.length === 0) return <>{vigencia.motivoNoLiquidable?.trim() || TEXTOS_VIGENCIA.ninguno}</>;
  const ocultos = lista.length - PROCESOS_FISCALES_VISIBLES;
  const visibles = abierto || ocultos <= 0 ? lista : lista.slice(0, PROCESOS_FISCALES_VISIBLES);
  return (
    <div className="flex flex-col items-start gap-1">
      <ul id={id} className="flex flex-col gap-1.5">
        {visibles.map((p, i) => {
          const detalle = detalleProcesoFiscal(p);
          return (
            <li key={`${p.codigo ?? ""}-${i}`} className="flex flex-col">
              <span>{p.descripcion?.trim() || TEXTOS_VIGENCIA.sinDescripcion}</span>
              {detalle ? <span className={TEXTO_SECUNDARIO_CLS}>{detalle}</span> : null}
            </li>
          );
        })}
      </ul>
      {ocultos > 0 ? (
        <button type="button" aria-expanded={abierto} aria-controls={id} onClick={() => setAbierto((a) => !a)} className={ENLACE_ACCION_CLS}>
          {abierto ? TEXTOS_VIGENCIA.verMenos : verMasProcesos(ocultos)}
        </button>
      ) : null}
    </div>
  );
}
