"use client";

import { useEffect, useEffectEvent, useState, type ReactNode } from "react";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { BOTON_REINTENTAR_CLS, CABECERA_TABLA_CLS, CABECERA_TABLA_ESTILO, CONTENEDOR_TABLA_CLS } from "@/components/comun/estilos";
import { mensajeErrorFijo } from "@/lib/errores";
import { formatoMonto, MONTO_SIN_DATO } from "@/lib/estadisticas/formato";
import type { FiltrosGerencial } from "@/lib/flota/tipos";

// Piezas compartidas de las vistas gerenciales (HU #14960): carga con sus cuatro estados, error con «Reintentar»,
// tabla del kit (§4.13) y monto completo («Sin dato» si es null, nunca $0).

export type Carga<T> = { tipo: "cargando" } | { tipo: "error"; error: unknown } | { tipo: "listo"; dato: T };

/** Carga de una vista gerencial con sus cuatro estados; `clave` reinicia (filtros, compañía, recarga). */
export function useCarga<T>(clave: string, cargar: (signal: AbortSignal) => Promise<T>, activa = true): [Carga<T>, () => void] {
  const [estado, setEstado] = useState<{ clave: string; carga: Carga<T> } | null>(null);
  const [vuelta, setVuelta] = useState(0);
  const pedir = useEffectEvent(cargar);
  const completa = `${clave}|${vuelta}`;
  useEffect(() => {
    if (!activa) return;
    const control = new AbortController();
    pedir(control.signal).then(
      (dato) => {
        if (!control.signal.aborted) setEstado({ clave: completa, carga: { tipo: "listo", dato } });
      },
      (error: unknown) => {
        if (!control.signal.aborted) setEstado({ clave: completa, carga: { tipo: "error", error } });
      },
    );
    return () => control.abort();
  }, [completa, activa]);
  return [estado?.clave === completa ? estado.carga : { tipo: "cargando" }, () => setVuelta((n) => n + 1)];
}

/** Valor que se estabiliza tras `ms` sin cambios (buscador instantáneo y simulador). */
export function useRetrasado<T>(valor: T, ms: number): T {
  const [retrasado, setRetrasado] = useState(valor);
  useEffect(() => {
    const t = setTimeout(() => setRetrasado(valor), ms);
    return () => clearTimeout(t);
  }, [valor, ms]);
  return retrasado;
}

export function Fallo({ error, onReintentar }: { error: unknown; onReintentar: () => void }) {
  return (
    <InlineAlert
      tone="error"
      title="No se pudo cargar la vista"
      action={
        <button type="button" onClick={onReintentar} className={BOTON_REINTENTAR_CLS}>
          Reintentar
        </button>
      }
    >
      {mensajeErrorFijo(error, "Revisa tu conexión e intenta de nuevo.")}
    </InlineAlert>
  );
}

export const monto = (v: number | null | undefined) =>
  typeof v === "number" ? <span className="tabular-nums">{formatoMonto(v)}</span> : <span className="text-[color:var(--di-text-tertiary)]">{MONTO_SIN_DATO}</span>;

export function Tabla({ titulo, columnas, children, derecha = [], minimo = "min-w-[640px]" }: { titulo: string; columnas: string[]; children: ReactNode; derecha?: string[]; minimo?: string }) {
  return (
    <div className={CONTENEDOR_TABLA_CLS}>
      <table aria-label={titulo} className={`w-full ${minimo} border-collapse text-sm`}>
        <thead>
          <tr>
            {columnas.map((c) => (
              <th key={c} scope="col" className={`${CABECERA_TABLA_CLS} ${derecha.includes(c) ? "text-right" : ""}`} style={CABECERA_TABLA_ESTILO}>
                {c}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

export interface VistaProps {
  filtros: FiltrosGerencial;
  empresa: string | null;
}

/** Etiquetas de los filtros y de las categorías del contrato (servicio, energía, antigüedad y estado de pago). */
export const SERVICIOS: ReadonlyArray<[string, string]> = [
  ["PARTICULAR", "Particular"],
  ["PUBLICO", "Público"],
  ["OFICIAL", "Oficial"],
  ["OTRO", "Otro"],
];
export const ENERGIAS: ReadonlyArray<[string, string]> = [
  ["COMBUSTION", "Combustión"],
  ["HIBRIDO", "Híbrido"],
  ["ELECTRICO", "Eléctrico"],
  ["OTRO", "Otro"],
];
export const ANTIGUEDADES: ReadonlyArray<[string, string]> = [
  ["0-2", "0 a 2 años"],
  ["3", "3 años"],
  ["4", "4 años"],
  ["5+", "5 años o más"],
];
/** Estado de la obligación (EstadoObligacion): el filtro «Estado de pago», que el contrato solo admite en la auditoría. */
export const ESTADOS_OBLIGACION: ReadonlyArray<[string, string]> = [
  ["ABIERTA", "Pendiente"],
  ["PAGADA", "Pagada"],
  ["SIN_OBLIGACION", "Sin obligación"],
  ["NO_LIQUIDABLE", "Deuda sin cuantificar"],
  ["INDETERMINADA", "Indeterminada"],
];
/** Estado de la flota en conteoPorEstado (donut del Resumen). */
export const ESTADOS_PAGO: ReadonlyArray<[string, string]> = [
  ["PAGADA_CON_DESCUENTO", "Pagada con descuento"],
  ["PAGADA", "Pagada"],
  ["PAGADA_CON_MORA", "Pagada con mora"],
  ["PENDIENTE_EN_VENTANA", "Pendiente por vencer"],
  ["PENDIENTE", "Pendiente"],
  ["SIN_OBLIGACION", "Sin obligación"],
  ["SIN_LIQUIDAR", "Sin liquidar"],
  ["DEUDA_SIN_CUANTIFICAR", "Deuda sin cuantificar"],
  ["INDETERMINADA", "Indeterminada"],
];

export const etiqueta = (pares: ReadonlyArray<[string, string]>, clave: string | null | undefined) =>
  clave ? (clave === "SIN_DATO" ? "Sin dato" : (pares.find(([c]) => c === clave)?.[1] ?? clave)) : null;
