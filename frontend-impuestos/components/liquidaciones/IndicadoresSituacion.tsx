"use client";

import { useId, useRef, useState, type FocusEvent, type KeyboardEvent, type ReactNode } from "react";
import { Icono } from "@flit/ui/Icono";
import { InlineAlert } from "@flit/ui/InlineAlert";
import { METRICAS_GRID_CLS } from "@flit/ui/TarjetaMetrica";
import { BOTON_REINTENTAR_CLS, ENLACE_ACCION_CLS } from "@/components/comun/estilos";
import { INDICADORES, VER_PARTICULARES, notaConDeuda, notaSinObligacion, textoServicioPublico } from "@/lib/flota/textos";
import type { FiltroSituacion, ResumenPlacas } from "@/lib/flota/tipos";
import { formatoCifra } from "@/lib/liquidaciones/formato";

export type CargaResumen = { tipo: "cargando" } | { tipo: "error"; texto: string } | { tipo: "listo"; resumen: ResumenPlacas };

type Clave = "CON_DEUDA" | "COACTIVO" | "AL_DIA" | "SIN_INFORMACION";

interface Indicador {
  clave: Clave;
  etiqueta: string;
  cifra: number | null;
  nota: string | null;
  /** Color de la cifra (token del kit): naranja si hay deuda, rojo si hay cobro coactivo, azul en el resto. */
  color: string;
}

// Misma forma que la tarjeta de cifra del kit en modo filtro (TarjetaMetrica): TarjetaMetrica usa aria-pressed y no
// admite role="tab"; aquí el grupo es un tablist con aria-selected. Solo tokens del kit, sin valores sueltos.
const TARJETA_CLS =
  "grid content-start gap-y-1 rounded-[9px] border p-4 text-left text-inherit border-[color:var(--di-border)] " +
  "bg-[var(--di-surface-elevated)] shadow-none cursor-pointer transition-colors duration-150 hover:bg-[color:var(--kit-hover)] " +
  "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[var(--kit-azul-texto)]";
const TARJETA_ACTIVA_CLS = "border-[color:var(--kit-azul-texto)] shadow-[inset_0_0_0_1px_var(--kit-azul-texto)] bg-[var(--di-accent-soft)]";
const AZUL = "var(--kit-azul-texto)";

function indicadores(r: ResumenPlacas | null): Indicador[] {
  return [
    {
      clave: "CON_DEUDA",
      etiqueta: INDICADORES.conDeuda,
      cifra: r?.conDeuda.placas ?? null,
      nota: r ? notaConDeuda(r.conDeuda) : null,
      color: r && r.conDeuda.placas > 0 ? "var(--badge-warning-fg)" : AZUL,
    },
    { clave: "COACTIVO", etiqueta: INDICADORES.coactivo, cifra: r?.coactivo.placas ?? null, nota: INDICADORES.notaCoactivo, color: r && r.coactivo.placas > 0 ? "var(--badge-danger-fg)" : AZUL },
    { clave: "AL_DIA", etiqueta: INDICADORES.alDia, cifra: r?.alDia.placas ?? null, nota: r && r.sinObligacion.placas > 0 ? notaSinObligacion(r.sinObligacion.placas) : null, color: AZUL },
    { clave: "SIN_INFORMACION", etiqueta: INDICADORES.sinInformacion, cifra: r?.sinInformacion.placas ?? null, nota: INDICADORES.notaSinInformacion, color: AZUL },
  ];
}

interface Props {
  carga: CargaResumen;
  /** `?situacion=` vigente (null = ninguna). */
  activa: FiltroSituacion | null;
  /** Pone o quita `?situacion=`; null la quita. */
  onElegir: (situacion: FiltroSituacion | null) => void;
  onReintentar: () => void;
  /** La grilla que filtran las tarjetas: va dentro del tabpanel que ellas controlan. */
  children: ReactNode;
}

/**
 * Indicadores que filtran la grilla de placas (impuestos.v1 1.6.0, GET /liquidaciones/placas/resumen): cuatro tarjetas en
 * un tablist (aria-selected; flechas, Inicio y Fin mueven el foco y la única parada de Tab va con él; al salir y volver,
 * la parada es la activa o la primera). Clic pone `?situacion=`; clic sobre la activa la quita. Debajo, el enlace de
 * servicio público alterna NO_APLICA (aria-pressed). La grilla (`children`) va en el tabpanel que controlan las tarjetas,
 * etiquetado por la activa o, sin activa, por el tablist. Su carga y su error son propios: si el resumen falla, las
 * tarjetas quedan en «—» con «Reintentar» y la grilla sigue funcionando.
 */
export function IndicadoresSituacion({ carga, activa, onElegir, onReintentar, children }: Props) {
  const id = useId();
  const idLista = `${id}-lista`;
  const idPanel = `${id}-panel`;
  /** Tarjeta con el foco dentro del tablist (null = el foco está fuera). */
  const [foco, setFoco] = useState<number | null>(null);
  const refs = useRef<Array<HTMLButtonElement | null>>([]);
  const resumen = carga.tipo === "listo" ? carga.resumen : null;
  const lista = indicadores(resumen);
  const indiceActivo = lista.findIndex((i) => i.clave === activa);
  const paradaTab = foco ?? (indiceActivo >= 0 ? indiceActivo : 0);
  const noAplica = resumen?.noAplica.placas ?? 0;
  const servicioPublicoActivo = activa === "NO_APLICA";

  function mover(e: KeyboardEvent<HTMLButtonElement>, i: number) {
    const n = lista.length;
    const destino = e.key === "ArrowRight" ? (i + 1) % n : e.key === "ArrowLeft" ? (i - 1 + n) % n : e.key === "Home" ? 0 : e.key === "End" ? n - 1 : null;
    if (destino === null) return;
    e.preventDefault();
    refs.current[destino]?.focus();
  }

  function salir(e: FocusEvent<HTMLDivElement>) {
    if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setFoco(null);
  }

  return (
    <>
      <div className="flex flex-col gap-2">
        <div
          id={idLista}
          role="tablist"
          aria-label="Situación de las placas"
          aria-busy={carga.tipo === "cargando" ? true : undefined}
          onBlur={salir}
          className={METRICAS_GRID_CLS}
        >
          {lista.map((ind, i) => {
            const seleccionada = ind.clave === activa;
            const nota = ind.nota && resumen ? ind.nota : null;
            return (
              <button
                key={ind.clave}
                ref={(el) => {
                  refs.current[i] = el;
                }}
                id={`${id}-t${i}`}
                type="button"
                role="tab"
                aria-selected={seleccionada}
                aria-controls={idPanel}
                tabIndex={i === paradaTab ? 0 : -1}
                aria-labelledby={`${id}-e${i} ${id}-c${i}`}
                aria-describedby={nota ? `${id}-n${i}` : undefined}
                onClick={() => onElegir(seleccionada ? null : ind.clave)}
                onKeyDown={(e) => mover(e, i)}
                onFocus={() => setFoco(i)}
                className={`${TARJETA_CLS} ${seleccionada ? TARJETA_ACTIVA_CLS : ""}`}
              >
                <span id={`${id}-e${i}`} className="text-sm font-medium text-[color:var(--di-text-primary)]">
                  {ind.etiqueta}
                </span>
                <span className="text-[length:var(--di-text-cifra)] font-bold leading-[1.1] tabular-nums" style={{ color: ind.cifra === null ? AZUL : ind.color }}>
                  <span id={`${id}-c${i}`}>{ind.cifra === null ? "—" : formatoCifra(ind.cifra)}</span>
                  {seleccionada ? (
                    <span aria-hidden="true" className="ml-2 inline-flex align-middle text-[color:var(--kit-azul-texto)]">
                      <Icono nombre="check" size={16} />
                    </span>
                  ) : null}
                </span>
                {nota ? (
                  <span id={`${id}-n${i}`} className="text-xs text-[color:var(--di-text-tertiary)]">
                    {nota}
                  </span>
                ) : null}
              </button>
            );
          })}
        </div>
        {carga.tipo === "error" ? (
          <InlineAlert
            tone="error"
            title="No se pudieron cargar los indicadores"
            action={
              <button type="button" onClick={onReintentar} aria-label="Reintentar los indicadores" className={BOTON_REINTENTAR_CLS}>
                Reintentar
              </button>
            }
          >
            {carga.texto}
          </InlineAlert>
        ) : null}
        {servicioPublicoActivo || noAplica > 0 ? (
          <div>
            <button type="button" aria-pressed={servicioPublicoActivo} onClick={() => onElegir(servicioPublicoActivo ? null : "NO_APLICA")} className={ENLACE_ACCION_CLS}>
              {servicioPublicoActivo ? VER_PARTICULARES : textoServicioPublico(noAplica)}
            </button>
          </div>
        ) : null}
      </div>
      <div id={idPanel} role="tabpanel" aria-labelledby={indiceActivo >= 0 ? `${id}-t${indiceActivo}` : idLista} className="flex flex-col gap-4">
        {children}
      </div>
    </>
  );
}
